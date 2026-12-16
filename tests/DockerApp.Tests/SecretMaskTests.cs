using DockerApp.Stacks;

namespace DockerApp.Tests;

/// <summary>What a tool shows an AI has the secrets hidden (decision 179): the pure mask, every shape and the known values.</summary>
public class SecretMaskTests
{
    // the marker is put together, so the text of a key block never stands in the source
    private const string Dash = "-----", Pk = "PRIV" + "ATE KEY";

    private static Masked Shape(string text) => SecretMask.Shapes.Apply(text);

    [Theory]
    [InlineData("DB_PASSWORD=hunter2hunter2", "DB_PASSWORD ***")]
    [InlineData("export API_KEY=abc123", "export API_KEY ***")]
    [InlineData("secret_token: abc123", "secret_token ***")]
    [InlineData("{\"password\": \"abc 123\", \"user\": \"bob\"}", "{\"password\" ***, \"user\": \"bob\"}")]
    [InlineData("Server=db;Database=x;Password=pa ss;Pwd=other;Timeout=5", "Server=db;Database=x;Password ***;Pwd ***;Timeout=5")]
    [InlineData("connect postgres://app:s3cr3t@db:5432/app now", "connect postgres://***@db:5432/app now")]
    [InlineData("Authorization: Bearer abc.def.ghi", "Authorization Bearer ***")]
    [InlineData("authorization: Basic dXNlcjpwdw==", "authorization Basic ***")]
    [InlineData("\"Authorization\": \"Bearer abc\"", "\"Authorization\" Bearer ***")]
    [InlineData("a\n" + Dash + "BEGIN RSA " + Pk + Dash + "\nMIIB\nxyz\n" + Dash + "END RSA " + Pk + Dash + "\nb", "a\n***\nb")]
    [InlineData(Dash + "BEGIN " + Pk + Dash + "\ncut off here", "***")]
    public void Each_shape_is_hidden_and_counted_once(string text, string expected)
    {
        var m = Shape(text);
        Assert.Equal(expected, m.Text);
        Assert.True(m.Count >= 1);
    }

    [Fact]
    public void Counts_are_per_value_and_the_answer_never_says_which()
    {
        var m = Shape("DB_PASSWORD=aaaaaa1 and TOKEN=bbbbbb2");
        Assert.Equal(("DB_PASSWORD *** and TOKEN ***", 2), (m.Text, m.Count));
        Assert.Equal(1, Shape("Authorization: Bearer x").Count);
        Assert.Equal(1, Shape("Server=a;Password=b;").Count);
    }

    [Theory]
    [InlineData("ready on port 8080")]
    [InlineData("services:\n  keycloak:\n    image: quay.io/keycloak:26\n    restart: always")]
    [InlineData("image: nginx:1.27\nenvironment:\n  - MODE=prod\n  - DB_HOST=db")]
    [InlineData("image: keycloak:26 and redis-key:7")]
    [InlineData("password=${DB_PASSWORD}")]
    [InlineData("PASSWORD ***")]
    [InlineData("Authorization header was missing")]
    [InlineData("https://example.com/a/b?x=1 and user@example.com")]
    public void Ordinary_text_stays_as_it_is(string text)
    {
        var m = Shape(text);
        Assert.Equal((text, 0), (m.Text, m.Count));
    }

    [Fact]
    public void Known_values_are_hidden_everywhere_longest_first_and_short_ones_are_left()
    {
        var mask = new SecretMask(["correct-horse", "correct-horse-battery", "abc", "plain-value-1"]);
        var m = mask.Apply("x correct-horse-battery y correct-horse z abc plain-value-1");
        Assert.Equal(("x *** y *** z abc ***", 3), (m.Text, m.Count));
    }

    [Fact]
    public void The_known_values_come_from_the_settings_file_and_from_the_secret_looking_environment_entries()
    {
        var env = SecretMask.EnvValues("# c\nA_PORT=8080\nDB_PASSWORD='long pass word'\nHOST=db.internal\n").ToList();
        Assert.Equal(["8080", "long pass word", "db.internal"], env);
        var compose = "services:\n  web:\n    image: x\n    environment:\n      - SESSION_SALT=salt-value-1\n      - MODE=prod\n      - API_TOKEN=${API_TOKEN}\n      JWT_SECRET: yaml-secret-1\n";
        Assert.Equal(["salt-value-1", "yaml-secret-1"], SecretMask.ComposeSecretValues(compose).ToList());
        var m = new SecretMask(env.Concat(SecretMask.ComposeSecretValues(compose))).Apply("login long pass word then salt-value-1; host db.internal");
        Assert.Equal(("login *** then ***; host ***", 3), (m.Text, m.Count));
    }

    [Fact]
    public void A_list_is_hidden_line_by_line_and_counted_together()
    {
        var (lines, count) = new SecretMask(["known-value-1"]).ApplyAll(["a known-value-1", "b", "TOKEN=xyz12345"]);
        Assert.Equal(["a ***", "b", "TOKEN ***"], lines);
        Assert.Equal(2, count);
    }
}
