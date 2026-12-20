using StalkerGamma.Gui.Services.Mods;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Tests.Mods;

public sealed class ModListWriterTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task WhileMo2IsOpen_RefusesAndLeavesTheFileAlone()
    {
        var path = _dir.WriteFile("modlist.txt", "+A\n");
        var writer = new ModListWriter(new Mo2Guard(() => true));
        var records = new List<ModListRecord> { new() { Status = ModStatus.Disabled, Name = "A" } };

        await Assert.ThrowsAsync<Mo2RunningException>(() => writer.SaveAsync(path, records));
        await Assert.ThrowsAsync<Mo2RunningException>(() => writer.EditAsync(path, _ => true));

        Assert.Equal("+A\n", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Mo2OpeningWhileAWriteWaits_RefusesThatWrite()
    {
        var path = _dir.WriteFile("modlist.txt", "+A\n");
        var running = false;
        var writer = new ModListWriter(new Mo2Guard(() => running));
        var release = new TaskCompletionSource();

        var first = writer.EditAsync(
            path,
            _ =>
            {
                release.Task.Wait(TestContext.Current.CancellationToken);
                return false;
            }
        );
        var firstRunning = Task.Run(() => first, TestContext.Current.CancellationToken);
        var second = writer.EditAsync(path, _ => true);
        running = true;
        release.SetResult();
        await firstRunning;

        await Assert.ThrowsAsync<Mo2RunningException>(() => second);
    }

    [Fact]
    public async Task OverlappingEdits_AllLand()
    {
        var path = _dir.WriteFile("modlist.txt", "# header\n");
        var writer = new ModListWriter(new Mo2Guard(() => false));

        await Task.WhenAll(
            Enumerable
                .Range(0, 40)
                .Select(i =>
                    Task.Run(
                        () =>
                            writer.EditAsync(
                                path,
                                mods =>
                                {
                                    mods.Add(new ModListRecord { Status = ModStatus.Enabled, Name = $"Mod {i}" });
                                    return true;
                                }
                            ),
                        TestContext.Current.CancellationToken
                    )
                )
        );

        var names = (await ModListUtility.GetModListAsync(path)).Select(m => m.Name).ToList();
        Assert.Equal(41, names.Count);
        Assert.All(Enumerable.Range(0, 40), i => Assert.Contains($"Mod {i}", names));
    }

    [Fact]
    public async Task EditReturningFalse_DoesNotWrite()
    {
        var path = _dir.WriteFile("modlist.txt", "+A");
        var writer = new ModListWriter(new Mo2Guard(() => false));

        var written = await writer.EditAsync(path, _ => false);

        Assert.False(written);
        Assert.Equal("+A", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
    }
}
