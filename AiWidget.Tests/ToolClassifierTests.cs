namespace AiWidget.Tests;

public class ToolClassifierTests
{
    [Theory]
    [InlineData("Bash", ToolKind.Shell)]
    [InlineData("PowerShell", ToolKind.Shell)]
    [InlineData("Grep", ToolKind.Search)]
    [InlineData("Read", ToolKind.Search)]
    [InlineData("MultiEdit", ToolKind.Edit)]
    [InlineData("WebFetch", ToolKind.Web)]
    [InlineData("mcp__github__create_issue", ToolKind.Web)]
    [InlineData("Task", ToolKind.Agent)]
    [InlineData("TodoWrite", ToolKind.None)]
    [InlineData(null, ToolKind.None)]
    public void FromClaude(string? name, ToolKind expected) => Assert.Equal(expected, ToolClassifier.FromClaude(name));

    [Theory]
    [InlineData("apply_patch", null, ToolKind.Edit)]
    [InlineData("view_image", null, ToolKind.Search)]
    [InlineData("spawn_agent", null, ToolKind.Agent)]
    [InlineData("mcp__browser__open", null, ToolKind.Web)]
    [InlineData("web__search", null, ToolKind.Web)]
    [InlineData("shell", """{"command":["bash","-lc","rg foo src"]}""", ToolKind.Search)]
    [InlineData("shell", """{"command":["bash","-lc","npm test"]}""", ToolKind.Shell)]
    [InlineData("exec_command", """{"cmd":"Get-Content README.md"}""", ToolKind.Search)]
    [InlineData("exec_command", """{"cmd":"dotnet build"}""", ToolKind.Shell)]
    [InlineData("exec_command", "not json", ToolKind.Shell)]
    [InlineData("unknown_tool", null, ToolKind.None)]
    public void FromCodex(string name, string? input, ToolKind expected) =>
        Assert.Equal(expected, ToolClassifier.FromCodex(name, input));

    [Theory]
    [InlineData("await tools.apply_patch({patch})", ToolKind.Edit)]
    [InlineData("await tools.spawn_agent({}); await tools.exec_command({cmd: 'ls'})", ToolKind.Agent)]
    [InlineData("await tools.exec_command({cmd: 'cat a.txt'})", ToolKind.Search)]
    [InlineData("await tools.exec_command({cmd: \"make\"})", ToolKind.Shell)]
    [InlineData("await tools.mcp__fs__read({})", ToolKind.Web)]
    [InlineData("console.log(1)", ToolKind.None)]
    public void FromCodexExecScript(string script, ToolKind expected) =>
        Assert.Equal(expected, ToolClassifier.FromCodex("exec", script));

    [Theory]
    [InlineData("""{"output":"{\"exit_code\":1}"}""", true)]
    [InlineData("Process exited with code 2", true)]
    [InlineData("Exit code: 0", false)]
    [InlineData("all good", false)]
    public void IsFailedCodexOutput(string line, bool expected) => Assert.Equal(expected, ToolClassifier.IsFailedCodexOutput(line));
}
