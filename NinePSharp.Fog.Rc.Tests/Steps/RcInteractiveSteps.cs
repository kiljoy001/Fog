using System.Text;
using NinePSharp.Fog.Rc.Tests.Support;
using Reqnroll;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests.Steps;

[Binding]
[Scope(Feature = "rc reads interactively as 9front rc -i does")]
public sealed class RcInteractiveSteps
{
    private string script = string.Empty;
    private RcReader? reader;

    [When("rc -i reads the script")]
    public async Task WhenRead(string text)
    {
        script = text;
        reader = await RcReader.ReadAsync(Encoding.UTF8.GetBytes(text + "\n"), "/fd/0", interactive: true);
    }

    // On a machine with no 9front configured the oracle leaves its comparison out.
    [Then("it prints")]
    public async Task ThenPrints(string expected)
    {
        Assert.Equal(expected, reader!.Output);
        string? nineFront = await NineFrontOracle.AskAsync("cat >/tmp/s <<'EOF9'\n" + script + "\nEOF9", "@{rfork e; prompt=('%' '+') rc -i </tmp/s >[2=1]}");
        if (nineFront is not null)
        {
            Assert.Equal(expected, nineFront);
        }
    }
}
