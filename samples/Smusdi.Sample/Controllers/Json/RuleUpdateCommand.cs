namespace Smusdi.Sample.Controllers.Json;

public class RuleUpdateCommand : Command
{
    public RuleUpdateCommand()
        : base("ruleUpdateCommand", CommandStatus.Created)
    {
    }

    public int RuleIndex { get; set; }
}
