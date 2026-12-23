using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Wasm.Tests.Support;
using NinePSharp.Messages;
using Reqnroll;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests.Steps;

[Binding]
public sealed class ReapSteps(WasmDriver driver)
{
    private static readonly TimeSpan Bound = WasmDriver.Bound;

    // The cap admits one guest. Absence cannot be shown by a poll, so after the first writer
    // appears this window proves the second guest was not admitted; it proves nothing positive.
    private static readonly TimeSpan AdmissionAbsenceWindow = TimeSpan.FromMilliseconds(500);
    private long child;
    private Waitmsg? waited;

    [When("the parent starts a spinning child and reaps it")]
    public async Task WhenSpinningChildIsReaped()
    {
        await StartSpinningChildAsync();
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        await driver.Init.Kernel.Processes[child].ReapAsync("kill");
        waited = await driver.Init.WaitAsync().WaitAsync(Bound);
        Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(5), $"the reap took {elapsed.Elapsed}");
    }

    [When("the parent posts kill to the spinning child and waits")]
    public async Task WhenKillNote()
    {
        await StartSpinningChildAsync();
        int note = await driver.Init.OpenAsync($"/proc/{child}/note", NinePConstants.OWRITE);
        await driver.Init.WriteAsync(note, "kill"u8.ToArray());
        await driver.Init.CloseAsync(note);
        waited = await driver.Init.WaitAsync().WaitAsync(Bound);
    }

    [When(@"^the parent starts a spinning child holding ""(.*)"" ORCLOSE as descriptor 3 and reaps it$")]
    public async Task WhenSpinningWithOrClose(string scratch)
    {
        var (output, fromOutput) = await driver.Init.PipeAsync();
        child = driver.Init.Fork(RforkFlags.Fdg, async process =>
        {
            await process.DupAsync(output, 1);
            await process.DupAsync(await process.OpenAsync(scratch, NinePConstants.OREAD | NinePConstants.ORCLOSE), 3);
            await process.CloseAsync(fromOutput);
            await process.CloseAsync(output);
            await process.ExecAsync("/bin/report", ["report"]);
        });
        await driver.Init.CloseAsync(output);
        await driver.Init.ReadAsync(fromOutput, 5).AsTask().WaitAsync(Bound);
        await driver.Init.CloseAsync(fromOutput);
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        await driver.Init.Kernel.Processes[child].ReapAsync("kill");
        waited = await driver.Init.WaitAsync().WaitAsync(Bound);
        Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(5), $"the reap took {elapsed.Elapsed}");
    }

    [When("the parent starts a spinning child and reaps it while its stdout stays open")]
    public async Task WhenReapKeepingPipe()
    {
        var (output, fromOutput) = await driver.Init.PipeAsync();
        child = driver.Init.Fork(RforkFlags.Fdg, async process =>
        {
            await process.DupAsync(output, 1);
            await process.CloseAsync(fromOutput);
            await process.CloseAsync(output);
            await process.ExecAsync("/bin/report", ["report"]);
        });
        await driver.Init.CloseAsync(output);
        await driver.Init.ReadAsync(fromOutput, 5).AsTask().WaitAsync(Bound);
        await driver.Init.Kernel.Processes[child].ReapAsync("kill");
        waited = await driver.Init.WaitAsync().WaitAsync(Bound);
        Assert.True((await driver.Init.ReadAsync(fromOutput, 1)).IsEmpty, "the reaped child's pipe did not see end of file");
        await driver.Init.CloseAsync(fromOutput);
    }

    [When("the parent starts a spinning child and leaves it running")]
    public async Task WhenStartsSpinningAndWaits()
    {
        await StartSpinningChildAsync();
        Task<Waitmsg> wait = driver.Init.WaitAsync();
        await Task.Delay(300);
        Assert.False(wait.IsCompleted, "the spinning child ended before it was reaped");
        await driver.Init.Kernel.Processes[child].ReapAsync("kill");
        waited = await wait.WaitAsync(Bound);
    }

    [When("the parent races a reap with a child that exits normally")]
    public async Task WhenReapRacesNormalExit()
    {
        var (output, fromOutput) = await driver.Init.PipeAsync();
        child = driver.Init.Fork(RforkFlags.Fdg, async process =>
        {
            await process.DupAsync(output, 1);
            await process.CloseAsync(fromOutput);
            await process.CloseAsync(output);
            await process.ExecAsync("/bin/report", ["report"]);
        });
        await driver.Init.CloseAsync(output);
        Task reap = driver.Init.Kernel.Processes[child].ReapAsync("kill");
        waited = await driver.Init.WaitAsync().WaitAsync(Bound);
        await reap;
        Task<Waitmsg> second = driver.Init.WaitAsync();
        Task finished = await Task.WhenAny(second, Task.Delay(200));
        if (finished == second)
        {
            Assert.True(second.IsFaulted, "a second Waitmsg was delivered");
        }

        await driver.Init.CloseAsync(fromOutput);
    }

    [Then("the child's one wait status is empty or kill")]
    public void ThenOneStatus()
    {
        string expected = child.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(waited!.Message == string.Empty || waited.Message == $"report {expected}: kill", waited.Message);
    }

    [When("the parent starts two spinning children under a one-guest cap and reaps the first")]
    public async Task WhenTwoUnderCap()
    {
        await WriteFileAsync("/tmp/first", string.Empty);
        await WriteFileAsync("/tmp/second", string.Empty);
        child = driver.Init.Fork(RforkFlags.Fdg, async process =>
        {
            await process.DupAsync(await process.OpenAsync("/tmp/first", NinePConstants.OWRITE), 1);
            await process.ExecAsync("/bin/report", ["report"]);
        });
        long second = driver.Init.Fork(RforkFlags.Fdg, async process =>
        {
            await process.DupAsync(await process.OpenAsync("/tmp/second", NinePConstants.OWRITE), 1);
            await process.ExecAsync("/bin/report", ["report"]);
        });
        ulong firstLength = 0;
        ulong secondLength = 0;
        for (int i = 0; i < 100 && firstLength == 0 && secondLength == 0; i++)
        {
            await Task.Delay(20);
            firstLength = (await driver.Init.StatAsync("/tmp/first")).Length;
            secondLength = (await driver.Init.StatAsync("/tmp/second")).Length;
        }

        // The cap admits one guest; absence cannot be polled, so this window proves the second guest was not admitted.
        await Task.Delay(AdmissionAbsenceWindow);
        firstLength = (await driver.Init.StatAsync("/tmp/first")).Length;
        secondLength = (await driver.Init.StatAsync("/tmp/second")).Length;
        Assert.True(firstLength == 5 ^ secondLength == 5, $"the cap admitted both: first={firstLength} second={secondLength}");
        long running = firstLength == 5 ? child : second;
        long waiting = firstLength == 5 ? second : child;
        child = running;

        await driver.Init.Kernel.Processes[running].ReapAsync("kill");
        waited = await driver.Init.WaitAsync().WaitAsync(Bound);
        string waitingFile = firstLength == 5 ? "/tmp/second" : "/tmp/first";
        for (int i = 0; i < 50 && (await driver.Init.StatAsync(waitingFile)).Length == 0; i++)
        {
            await Task.Delay(20);
        }

        Assert.Equal(5UL, (await driver.Init.StatAsync(waitingFile)).Length);
        await driver.Init.Kernel.Processes[waiting].ReapAsync("kill");
        await driver.Init.WaitAsync().WaitAsync(Bound);
    }

    [Then(@"^the reap wait message for it is ""(.*)""$")]
    public void ThenReapWait(string message)
        => Assert.Equal(message.Replace("<pid>", child.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal), waited!.Message);

    [Then("the reaped child has no proc entry")]
    public async Task ThenNoProcEntry()
        => await Assert.ThrowsAsync<SyscallException>(async () => await driver.Init.StatAsync($"/proc/{child}"));

    private async Task StartSpinningChildAsync()
    {
        var (output, fromOutput) = await driver.Init.PipeAsync();
        child = driver.Init.Fork(RforkFlags.Fdg, async process =>
        {
            await process.DupAsync(output, 1);
            await process.CloseAsync(fromOutput);
            await process.CloseAsync(output);
            await process.ExecAsync("/bin/report", ["report"]);
        });
        await driver.Init.CloseAsync(output);
        await driver.Init.ReadAsync(fromOutput, 5).AsTask().WaitAsync(Bound);
        await driver.Init.CloseAsync(fromOutput);
    }

    private async Task WriteFileAsync(string path, string text)
    {
        int fd = await driver.Init.CreateAsync(path, NinePConstants.OWRITE, 0b110_110_110);
        await driver.Init.WriteAsync(fd, System.Text.Encoding.UTF8.GetBytes(text));
        await driver.Init.CloseAsync(fd);
    }
}
