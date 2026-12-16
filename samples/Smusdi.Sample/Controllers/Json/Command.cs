namespace Smusdi.Sample.Controllers.Json;

public abstract class Command(string type, CommandStatus status)
{
    public string Type { get; } = type;

    public CommandStatus Status { get; } = status;
}
