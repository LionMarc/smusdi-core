using System.IO.Abstractions;
using System.Text.Json.Serialization;
using Asp.Versioning.OpenApi;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Rewrite;
using Microsoft.Extensions.FileProviders;
using Serilog;
using Smusdi.Core.Compression;
using Smusdi.Core.Configuration;
using Smusdi.Core.Extensibility;
using Smusdi.Core.HealthChecks;
using Smusdi.Core.Helpers;
using Smusdi.Core.Info;
using Smusdi.Core.Json;
using Smusdi.Core.Logging;
using Smusdi.Core.Multipart;
using Smusdi.Core.Pipeline;
using Smusdi.Core.Validation;
using Smusdi.Extensibility;

namespace Smusdi.Core;

public class SmusdiService : IDisposable
{
    public const string CorsPolicy = "MyCorsPolicy";

    private ISecurityConfigurator? securityConfigurator;

    public WebApplicationBuilder? WebApplicationBuilder { get; private set; }

    public WebApplication? WebApplication { get; private set; }

    public static Task InitAndRunAsync(string[] args) => InitAndRunAsync<SmusdiService>(args);

    public static async Task InitAndRunAsync<T>(string[] args)
        where T : SmusdiService, new()
    {
        var service = new T();
        service.CreateAndInitializeBuider(args);
        service.Build();
        service.ConfigureWebApplication();

        await service.ExecuteBeforeRunImplementations();

        await service.RunAsync();
    }

    public virtual void CreateAndInitializeBuider(string[] args)
    {
        EnvFileHelper.ReadEnvFileIfExists();
        var webApplicationOptions = new WebApplicationOptions
        {
            Args = args,
        };

        var builder = ConfigurationBuilding.CreateBuilderWithAppsettingsReloadSetting(
                () => WebApplication.CreateBuilder(webApplicationOptions))
            .InitConfiguration(args)
            .InitLoggerConfiguration();

        var smusdiOptions = SmusdiOptions.GetSmusdiOptions(builder.Configuration);

        FluentValidationSetup.SetupGlobal();

        // First get all the available configurators
        this.securityConfigurator = ScrutorHelpers.GetImplementationsOf<ISecurityConfigurator>(builder.Configuration)
            .FirstOrDefault();

        // Now register all the services.
        if (smusdiOptions.NoVersioning != true)
        {
            builder.Services
                .AddApiVersioning(options =>
                {
                    options.ReportApiVersions = true;
                })
                .AddMvc()
                .AddApiExplorer(options =>
                {
                    options.SubstituteApiVersionInUrl = true;
                })
                .AddOpenApi();
        }
        else
        {
            UnversionedOpenApiSetup.AddServices(builder.Services);
        }

        ReverseProxySetup.ConfigureOpenApi(builder.Services, smusdiOptions.ReverseProxy);

        builder.Services
            .Configure<SmusdiOptions>(builder.Configuration.GetSection(SmusdiOptions.SectionName))
            .AddMemoryCache()
            .AddSingleton<IFileSystem, FileSystem>()
            .AddAllHealthChecks()
            .AddEndpointsApiExplorer()
            .AddResponseCompression(smusdiOptions)
            .AddProblemDetails(options =>
            {
                options.CustomizeProblemDetails = context =>
                {
                    if (context.Exception is not null)
                    {
                        context.ProblemDetails.Detail ??= context.Exception.Message;
                        context.ProblemDetails.Type = context.Exception.GetType().ToString();
                    }
                };
            })
            .AddHttpLogging(options => options.LoggingFields = HttpLoggingFields.All);

        this.securityConfigurator?.Add(builder.Services, builder.Configuration);

        var mvcBuilder = builder.Services.AddControllers().AddJsonOptions(j => j.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        mvcBuilder.AddParts(smusdiOptions);
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

        builder.Services
            .AddCors(o => o.AddPolicy(CorsPolicy, builder => builder.AllowAnyOrigin()
            .AllowAnyMethod()
            .AllowAnyHeader()));

        builder.Services
            .AddSingleton(TimeProvider.System)
            .AddScoped(typeof(IPipelineBuilder<>), typeof(PipelineBuilder<>))
            .SetupMultipartMaxSizes(smusdiOptions)
            .AddJsonSerializerWithJsonOptions()
            .AddApplicationServices<IServicesRegistrator>(builder.Configuration)
            .AddBeforeRunImplementations(builder.Configuration);

        this.WebApplicationBuilder = builder;
    }

    public virtual void Build()
    {
        if (this.WebApplicationBuilder == null)
        {
            return;
        }

        this.WebApplication = this.WebApplicationBuilder.Build();
    }

    public virtual void ConfigureWebApplication()
    {
        if (this.WebApplication == null)
        {
            return;
        }

        var smusdiOptions = SmusdiOptions.GetSmusdiOptions(this.WebApplication.Configuration);

        ReverseProxySetup.ConfigureMiddleware(this.WebApplication, smusdiOptions.ReverseProxy);

        // We cannot use here IFileSystem because it is not possible to test it when using file system mock :-(
        var fileName = "urlRewriteRules.txt";
        if (File.Exists(fileName))
        {
            using var reader = File.OpenText(fileName);
            var options = new RewriteOptions().AddApacheModRewrite(reader);
            this.WebApplication.UseRewriter(options);
        }

        this.WebApplication
            .UseResponseCompression(smusdiOptions);

        if (smusdiOptions.StaticSites.Count > 0)
        {
            foreach (var site in smusdiOptions.StaticSites)
            {
                var folder = Path.Combine(this.WebApplication.Environment.ContentRootPath, site.Folder);
                if (Directory.Exists(folder))
                {
                    var options = new DefaultFilesOptions
                    {
                        RequestPath = new PathString(site.RequestPath),
                        FileProvider = new PhysicalFileProvider(folder),
                    };

                    this.WebApplication.UseDefaultFiles(options);
                }
            }

            foreach (var site in smusdiOptions.StaticSites)
            {
                var folder = Path.Combine(this.WebApplication.Environment.ContentRootPath, site.Folder);
                if (Directory.Exists(folder))
                {
                    this.WebApplication.UseStaticFiles(new StaticFileOptions
                    {
                        FileProvider = new PhysicalFileProvider(folder),
                        RequestPath = site.RequestPath,
                        ServeUnknownFileTypes = site.ServeUnknownFileTypes,
                    });
                }
            }
        }

        this.WebApplication
            .UseCors(CorsPolicy)
            .UseHttpLogging()
            .UseExceptionHandler()
            .UseStatusCodePages();

        this.securityConfigurator?.Configure(this.WebApplication, this.WebApplication.Configuration);

        this.WebApplication.MapControllers();
        if (smusdiOptions.NoVersioning == true)
        {
            UnversionedOpenApiSetup.MapEndpoint(this.WebApplication);
        }
        else
        {
            this.WebApplication.MapOpenApi().WithDocumentPerVersion();
        }

        this.WebApplication
            .UseHealthChecks()
            .UseInfoEndpoint()
            .ApplyCustomConfigurators();
    }

    public virtual Task RunAsync() => this.WebApplication?.RunAsync() ?? Task.CompletedTask;

    public virtual void Run() => this.WebApplication?.Run();

    public async Task ExecuteBeforeRunImplementations()
    {
        if (this.WebApplication != null)
        {
            using var scope = this.WebApplication.Services.CreateScope();
            var logger = scope.ServiceProvider.GetRequiredService<ILogger>();
            var beforeRunImplementations = scope.ServiceProvider.GetServices<IBeforeRun>();
            var log = $"[BeforeRun] {beforeRunImplementations.Count()} implementations of IBeforeRun found";
            logger.Information(log);
            foreach (var beforeRunImplementation in beforeRunImplementations)
            {
                log = $"[BeforeRun] Executing {beforeRunImplementation.GetType().AssemblyQualifiedName}";
                logger.Information(log);
                await beforeRunImplementation.Execute();
            }
        }
    }

    public void Dispose()
    {
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing && this.WebApplication != null)
        {
            this.WebApplication.DisposeAsync().GetAwaiter().GetResult();
            this.WebApplication = null;
            this.WebApplicationBuilder = null;
        }
    }
}
