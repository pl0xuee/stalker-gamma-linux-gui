using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Tests.Foundation;

public sealed class ConfigVdfServiceTests : IDisposable
{
    private const long AppId = 3123456789;

    private readonly TempDir _root = new();
    private readonly SteamInstallation _steam;
    private readonly ConfigVdfService _service = new();

    public ConfigVdfServiceTests() => _steam = new SteamInstallation(_root.Path, "12345678");

    public void Dispose() => _root.Dispose();

    private void WriteConfig(string text) => _root.WriteFile("config/config.vdf", text);

    private string ReadConfig() => File.ReadAllText(_steam.ConfigVdfPath);

    private const string WithMapping = """
        "InstallConfigStore"
        {
        	"Software"
        	{
        		"Valve"
        		{
        			"Steam"
        			{
        				"CompatToolMapping"
        				{
        					"0"
        					{
        						"name"		"proton_experimental"
        						"config"		""
        						"priority"		"75"
        					}
        				}
        				"Apps"
        				{
        					"3123456789"
        					{
        						"cloud"		"1"
        					}
        				}
        			}
        		}
        	}
        }

        """;

    [Fact]
    public void SetCompatTool_AddsEntryToExistingMapping()
    {
        WriteConfig(WithMapping);

        _service.SetCompatTool(_steam, AppId, "GE-Proton10-4");

        Assert.Equal("GE-Proton10-4", _service.GetCompatTool(_steam, AppId));
        Assert.Equal("proton_experimental", _service.GetCompatTool(_steam, 0));
    }

    [Fact]
    public void SetCompatTool_RunTwice_ReplacesInsteadOfDuplicating()
    {
        WriteConfig(WithMapping);

        _service.SetCompatTool(_steam, AppId, "GE-Proton10-4");
        _service.SetCompatTool(_steam, AppId, "proton-cachyos-10.0");

        Assert.Equal("proton-cachyos-10.0", _service.GetCompatTool(_steam, AppId));
        var text = ReadConfig();
        Assert.DoesNotContain("GE-Proton10-4", text);
        Assert.Equal(1, CountOccurrences(text, "\"name\"\t\t\"proton-cachyos-10.0\""));
    }

    [Fact]
    public void SetCompatTool_LeavesSameNumberedBlocksOutsideTheMappingAlone()
    {
        WriteConfig(WithMapping);

        _service.SetCompatTool(_steam, AppId, "GE-Proton10-4");
        _service.SetCompatTool(_steam, AppId, "GE-Proton10-5");

        Assert.Contains("\"cloud\"\t\t\"1\"", ReadConfig());
    }

    [Fact]
    public void SetCompatTool_CreatesMappingWhenMissing()
    {
        WriteConfig(
            """
            "InstallConfigStore"
            {
            	"Software"
            	{
            		"Valve"
            		{
            			"Steam"
            			{
            				"AutoUpdateWindowEnabled"		"0"
            			}
            		}
            	}
            }

            """
        );

        _service.SetCompatTool(_steam, AppId, "GE-Proton10-4");

        Assert.Equal("GE-Proton10-4", _service.GetCompatTool(_steam, AppId));
        Assert.Contains("\"AutoUpdateWindowEnabled\"\t\t\"0\"", ReadConfig());
    }

    [Fact]
    public void SetCompatTool_MatchesMappingKeyCaseInsensitively()
    {
        WriteConfig(WithMapping.Replace("CompatToolMapping", "compattoolmapping"));

        _service.SetCompatTool(_steam, AppId, "GE-Proton10-4");

        Assert.Equal("GE-Proton10-4", _service.GetCompatTool(_steam, AppId));
        Assert.Equal(1, CountOccurrences(ReadConfig().ToLowerInvariant(), "\"compattoolmapping\""));
    }

    [Fact]
    public void SetCompatTool_BacksUpTheOriginal()
    {
        WriteConfig(WithMapping);

        _service.SetCompatTool(_steam, AppId, "GE-Proton10-4");

        var backup = Assert.Single(Directory.GetFiles(_root.Join("config", "backups"), "config_*.bak"));
        Assert.Equal(WithMapping, File.ReadAllText(backup));
    }

    [Fact]
    public void SetCompatTool_WithoutConfigFile_Throws()
    {
        Assert.Throws<FileNotFoundException>(() => _service.SetCompatTool(_steam, AppId, "GE-Proton10-4"));
    }

    [Fact]
    public void SetCompatTool_WithoutSteamBlock_Throws()
    {
        WriteConfig("\"InstallConfigStore\"\n{\n}\n");

        Assert.Throws<InvalidDataException>(() => _service.SetCompatTool(_steam, AppId, "GE-Proton10-4"));
    }

    [Fact]
    public void GetCompatTool_UnknownApp_IsNull()
    {
        WriteConfig(WithMapping);

        Assert.Null(_service.GetCompatTool(_steam, AppId));
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + 1, StringComparison.Ordinal))
        {
            count++;
        }
        return count;
    }
}
