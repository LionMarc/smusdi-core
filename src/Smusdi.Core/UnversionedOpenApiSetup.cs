namespace Smusdi.Core;

#pragma warning disable AV0029 // Unversioned OpenAPI setup intentionally does not configure API versioning.
#pragma warning disable AV0030 // Unversioned OpenAPI mapping intentionally exposes a single document.
internal static class UnversionedOpenApiSetup
{
    public static void AddServices(IServiceCollection services) => services.AddOpenApi();

    public static void MapEndpoint(WebApplication webApplication) => webApplication.MapOpenApi();
}
#pragma warning restore AV0030
#pragma warning restore AV0029
