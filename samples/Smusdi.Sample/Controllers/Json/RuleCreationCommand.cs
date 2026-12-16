namespace Smusdi.Sample.Controllers.Json;

public class RuleCreationCommand : Command
{
    public RuleCreationCommand()
        : base("ruleCreationCommand", CommandStatus.Created)
    {
    }

    public string RuleType { get; set; } = "Comment";
}
