using PartsMcp;

// stdio MCP server: one JSON-RPC message per line on stdin, one answer per line on stdout; nothing else is ever written to stdout (a log would go to stderr)
var baseDir = PartsServer.FindBase(args.Length > 0 ? args[0] : Environment.GetEnvironmentVariable("PARTS_MCP_BASE"));
if (baseDir is null)
{
    Console.Error.WriteLine("parts-mcp: docs/parts.json not found; give the base folder as the first argument or in PARTS_MCP_BASE.");
    return 1;
}
var output = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
await PartsServer.RunAsync(Console.In, output, baseDir);
return 0;
