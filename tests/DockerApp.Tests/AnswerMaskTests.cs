using DockerApp.Stacks;

namespace DockerApp.Tests;

/// <summary>The placeholders a text is rendered with for a tool, and the hiding of the settings' values in an answer. Pure.</summary>
public class AnswerMaskTests
{
    private const string Value = "Zq7Kp2Xv9Lm4Rt8Wc3Bn6Hs";

    [Fact]
    public void Placeholders_keep_the_names_and_no_value_and_the_mask_reads_every_form_of_a_setting()
    {
        const string env = "A=" + Value + "\nPORT=8096\nON=true\nEMPTY=\nDIR=/srv/private-place\nexport B: 'quoted-" + Value + "'\nMANY=\"first-line-secret\nsecond-line-secret\"\nAFTER=behind-the-lines\n";
        Assert.Equal("A=env-a\nPORT=10000\nON=true\nEMPTY=\nDIR=/env-dir\nB=env-b\nMANY=env-many\nAFTER=env-after\n", EnvFile.Placeholders(env));
        var mask = new AnswerMask(EnvFile.Everything(env + "API_KEY=host.example.com:pass-part\nX=a$b$c-long\n"), "demo");
        foreach (var said in new[] { Value, "quoted-" + Value, "second-line-secret", "behind-the-lines", "pass-part", "a$$b$$c-long", "/srv/private-place" })
            Assert.Equal("is *** here", mask.Text("is " + said + " here"));
    }
}
