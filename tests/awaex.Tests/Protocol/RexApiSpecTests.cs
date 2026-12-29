using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Awaex.Protocol;
using Xunit;

namespace awaex.Tests.Protocol;

public sealed class RexApiSpecTests
{
  [Fact]
  public void Generated_spec_covers_every_rpc_call_in_source()
  {
    Assert.True(RexApiSpec.HasMethod("session.focus_window"));
    Assert.True(RexApiSpec.HasMethod("client.perform"));
    Assert.True(RexApiSpec.HasMethod("hosts.list"));
    Assert.Equal("session.focus_window: missing required field 'window_id'.",
      RexApiSpec.Validate("session.focus_window", new System.Text.Json.Nodes.JsonObject
      {
        ["session_id"] = "session:1",
      }));

    var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    var call = new Regex(@"Call(?:Ordered)?Async\(""([a-z_]+\.[a-z_]+)""");
    foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
    {
      foreach (Match m in call.Matches(File.ReadAllText(file)))
        Assert.True(RexApiSpec.HasMethod(m.Groups[1].Value),
          $"RPC method '{m.Groups[1].Value}' in {Path.GetFileName(file)} is missing from rex-api.json");
    }
  }
}
