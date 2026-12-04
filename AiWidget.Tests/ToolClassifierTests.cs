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

public class CommandClassifierTests
{
    [Theory]
    [InlineData("rm -rf build", CommandKind.Danger)]
    [InlineData("rm -fr /tmp/x", CommandKind.Danger)]
    [InlineData("rm -r -f node_modules", CommandKind.Danger)]
    [InlineData("rm file.txt", CommandKind.Other)]
    [InlineData("git push --force origin main", CommandKind.Danger)]
    [InlineData("git push -f", CommandKind.Danger)]
    [InlineData("git push --force-with-lease", CommandKind.Danger)]
    [InlineData("git reset --hard HEAD~1", CommandKind.Danger)]
    [InlineData("git clean -fdx", CommandKind.Danger)]
    [InlineData("psql -c 'DROP TABLE users'", CommandKind.Danger)]
    [InlineData("Remove-Item -Recurse -Force .\bin", CommandKind.Danger)]
    [InlineData("rd /s /q build", CommandKind.Danger)]
    [InlineData("git push origin feature", CommandKind.Push)]
    [InlineData("git -C repo push", CommandKind.Push)]
    [InlineData("git add -A && git commit -m \"x\" && git push", CommandKind.Push)]
    [InlineData("git commit -m \"Fix\"", CommandKind.Commit)]
    [InlineData("git -c user.name=x commit --amend", CommandKind.Commit)]
    [InlineData("git log --grep push", CommandKind.Other)]
    [InlineData("dotnet test", CommandKind.Test)]
    [InlineData("npm run test -- --watch=false", CommandKind.Test)]
    [InlineData("pnpm test", CommandKind.Test)]
    [InlineData("cd src && pytest -q", CommandKind.Test)]
    [InlineData("python -m pytest tests", CommandKind.Test)]
    [InlineData("go test ./...", CommandKind.Test)]
    [InlineData("cargo test", CommandKind.Test)]
    [InlineData("./gradlew test", CommandKind.Test)]
    [InlineData("npx vitest run", CommandKind.Test)]
    [InlineData("dotnet build", CommandKind.Other)]
    [InlineData("cat test.txt", CommandKind.Other)]
    [InlineData(null, CommandKind.Other)]
    public void CommandOf(string? command, CommandKind expected) => Assert.Equal(expected, ToolClassifier.CommandOf(command));

    [Theory]
    [InlineData("shell", """{"command":["bash","-lc","git commit -m x"]}""", CommandKind.Commit)]
    [InlineData("exec_command", """{"cmd":"npm test"}""", CommandKind.Test)]
    [InlineData("exec", "await tools.exec_command({cmd: 'rm -rf dist'})", CommandKind.Danger)]
    [InlineData("apply_patch", null, CommandKind.Other)]
    public void CommandOfCodex(string name, string? input, CommandKind expected) =>
        Assert.Equal(expected, ToolClassifier.CommandOfCodex(name, input));
}
