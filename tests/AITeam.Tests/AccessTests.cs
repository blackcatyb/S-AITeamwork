using System.Text;
using System.Text.Json;
using AITeam.Models;
using AITeam.Services;
using AITeam.Testing;
using AITeam.Tools;

namespace AITeam.Tests;

/// <summary>Quyền gửi cho từng CLI, và nhóm công cụ kiểm thử. Không mở cửa sổ nào.</summary>
public class AccessTests
{
    private static readonly AppPaths Paths = new(@"D:\x");
    private static readonly ClaudeTool Claude = new(Paths, () => null);
    private static readonly CodexTool Codex = new(Paths, () => null);
    private static readonly AntigravityTool Antigravity = new(Paths, () => null);

    private static List<string> Arguments(CliTool tool, ProjectAccess access) => RunParserTests.Arguments(tool, new RunRequest
    {
        Task = AiTask.Write, Prompt = "p", Folder = @"C:\dự án", Access = access, Choice = new ToolChoice { ToolId = tool.Id }
    });

    [Fact]
    public void Khong_bat_thi_khong_co_quyen_chay_lenh()
    {
        Assert.DoesNotContain(Arguments(Claude, ProjectAccess.Edit), a => a.Contains("Bash") || a.Contains("PowerShell") || a == "--mcp-config");
        Assert.DoesNotContain("-c", Arguments(Codex, ProjectAccess.Edit));
    }

    [Theory]
    [InlineData(ProjectAccess.Full)]
    [InlineData(ProjectAccess.Test)]
    public void Toan_quyen_khong_dung_co_bo_qua_kiem_tra(ProjectAccess access)
    {
        foreach (var tool in new CliTool[] { Claude, Codex, Antigravity })
        {
            var text = string.Join(' ', Arguments(tool, access));
            Assert.DoesNotContain("dangerously", text);
            Assert.DoesNotContain("bypass", text);
            Assert.DoesNotContain("danger-full-access", text);
        }
        var claude = Arguments(Claude, access);
        Assert.Equal("auto", claude[claude.IndexOf("--permission-mode") + 1]);
        Assert.Contains("--restricted", claude);
        var codex = Arguments(Codex, access);
        Assert.Equal("workspace-write", codex[codex.IndexOf("--sandbox") + 1]);
        Assert.Equal(access == ProjectAccess.Test, codex.Any(a => a.StartsWith("mcp_servers.kiem_thu.command=")));
        Assert.Contains(Arguments(Antigravity, access), a => a.Contains("command(*)")); // vẫn cấm chạy lệnh
    }

    [Fact]
    public void Cau_hinh_cong_cu_kiem_thu_cho_Claude_la_JSON_dung()
    {
        var arguments = Arguments(Claude, ProjectAccess.Test);
        using var json = JsonDocument.Parse(arguments[arguments.IndexOf("--mcp-config") + 1]);
        var run = json.RootElement.GetProperty("mcpServers").GetProperty("kiem_thu").GetProperty("args").EnumerateArray().Select(a => a.GetString()).ToList();
        Assert.Equal(@"C:\dự án", run[run.IndexOf(TestServer.Argument) + 1]);
    }

    [Theory]
    [InlineData(AiTask.Plan, ProjectAccess.Edit)]
    [InlineData(AiTask.Review, ProjectAccess.Edit)]
    [InlineData(AiTask.TeamPlan, ProjectAccess.Edit)]
    [InlineData(AiTask.Image, ProjectAccess.Edit)]
    [InlineData(AiTask.Part, ProjectAccess.Full)]
    [InlineData(AiTask.Write, ProjectAccess.Test)]
    [InlineData(AiTask.Fix, ProjectAccess.Test)]
    [InlineData(AiTask.Merge, ProjectAccess.Test)]
    public void Chi_buoc_ghi_file_moi_co_quyen(AiTask task, ProjectAccess expected)
    {
        Assert.Equal(expected, AiCaller.Allowed(task, Claude, ProjectAccess.Test));
        Assert.Equal(ProjectAccess.Edit, AiCaller.Allowed(task, Antigravity, ProjectAccess.Test));
        Assert.Equal(ProjectAccess.Edit, AiCaller.Allowed(task, Claude, ProjectAccess.Edit));
    }

    // ----- Nhóm công cụ kiểm thử -----

    [Fact]
    public void Chi_mo_file_trong_du_an_hoac_localhost()
    {
        using var temp = new TempFolder();
        var folder = temp.Sub("dự án");
        File.WriteAllText(Path.Combine(folder, "index.html"), "x");
        File.WriteAllText(Path.Combine(folder, "chay.cmd"), "x");
        File.WriteAllText(Path.Combine(temp.Path, "ngoai.html"), "x");
        using var app = new TestedApp(folder, temp.Sub("tạm"));
        Assert.StartsWith("--app=file:///", app.Prepare("index.html").ArgumentList[0]);
        Assert.Equal("--app=http://localhost:8000/a", app.Prepare("http://localhost:8000/a").ArgumentList[0]);
        foreach (var bad in new[]
        {
            "../ngoai.html", "chay.cmd", "khong-co.html", "https://example.com/", "http://localhost.example.com/", "http://a@localhost/",
            @"C:\Windows\notepad.exe", "file:///C:/Windows/win.ini", "ms-settings:"
        })
            Assert.Throws<ToolException>(() => app.Prepare(bad));
    }

    [Theory]
    [InlineData("Enter", 0x0D, false)]
    [InlineData("a", 0x41, false)]
    [InlineData("ctrl+z", 0x5A, true)]
    [InlineData("f11", 0x7A, false)]
    public void Phim_duoc_phep(string key, int code, bool control) => Assert.Equal(((ushort)code, control), TestedApp.ReadKey(key));

    [Theory]
    [InlineData("win+r")]
    [InlineData("alt+tab")]
    [InlineData("alt+f4")]
    [InlineData("ctrl+v")]
    [InlineData("ctrl+c")]
    [InlineData("f12")]
    public void Phim_bi_cam(string key) => Assert.Throws<ToolException>(() => TestedApp.ReadKey(key));

    private sealed class FakeApp : ITestedApp
    {
        public List<string> Calls { get; } = [];

        private TestReply Note(string text)
        {
            Calls.Add(text);
            return new TestReply(text);
        }

        public TestReply Open(string target) => target == "hong" ? throw new ToolException("Không mở được.") : Note($"mở {target}");
        public TestReply Screenshot() => new("ảnh", [1, 2, 3]);
        public TestReply ListElements() => Note("liệt kê");
        public TestReply Click(int x, int y, bool twice) => Note($"bấm {x},{y},{twice}");
        public TestReply Type(string text) => Note($"gõ {text}");
        public TestReply Press(string key) => Note($"phím {key}");
        public TestReply Scroll(int x, int y, int steps) => Note($"cuộn {steps}");
        public TestReply Close() => Note("đóng");
        public void Dispose() { }
    }

    [Fact]
    public async Task Trao_doi_voi_CLI_theo_giao_thuc_MCP()
    {
        var app = new FakeApp();
        var input = """
            {"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}
            {"jsonrpc":"2.0","method":"notifications/initialized"}
            {"jsonrpc":"2.0","id":"a","method":"tools/list"}
            {"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"click","arguments":{"x":10,"y":20}}}
            {"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"screenshot","arguments":{}}}
            {"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"open_app","arguments":{"target":"hong"}}}
            {"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"type_text"}}
            {"jsonrpc":"2.0","id":6,"method":"la"}
            """;
        var output = new MemoryStream();
        await new TestServer(app).RunAsync(new MemoryStream(Encoding.UTF8.GetBytes(input)), output);
        var replies = Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement).ToList();

        Assert.Equal(7, replies.Count); // thông báo thì không trả lời
        Assert.Equal("2025-06-18", replies[0].GetProperty("result").GetProperty("protocolVersion").GetString());
        Assert.Equal("a", replies[1].GetProperty("id").GetString());
        Assert.Equal(8, replies[1].GetProperty("result").GetProperty("tools").GetArrayLength());
        Assert.Equal(["bấm 10,20,False"], app.Calls);
        Assert.Equal("AQID", replies[3].GetProperty("result").GetProperty("content")[1].GetProperty("data").GetString());
        Assert.True(replies[4].GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Contains("text", replies[5].GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal(-32601, replies[6].GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public void Nhan_ra_thao_tac_chay_lenh_va_kiem_thu()
    {
        static Activity Read(IRunParser parser, string line)
        {
            Assert.True(JsonLines.TryParse(line, out var json));
            return parser.Read(json).OfType<Activity>().Last(a => a.Kind != ActivityKind.Thinking);
        }
        var claude = Read(new ClaudeRunParser(@"C:\x"), """{"type":"assistant","message":{"content":[{"type":"tool_use","id":"1","name":"PowerShell","input":{"command":"npm test"}}]}}""");
        Assert.Equal((ActivityKind.Command, "npm test"), (claude.Kind, claude.Target));
        claude = Read(new ClaudeRunParser(@"C:\x"), """{"type":"assistant","message":{"content":[{"type":"tool_use","id":"2","name":"mcp__kiem_thu__click","input":{}}]}}""");
        Assert.Equal("Thử sản phẩm: bấm chuột", ActivityMapper.Finished(claude));
        var codex = Read(new CodexRunParser(@"C:\x"), """{"type":"item.completed","item":{"id":"1","type":"mcp_tool_call","server":"kiem_thu","tool":"open_app","status":"completed"}}""");
        Assert.Equal((ActivityKind.Test, "open_app"), (codex.Kind, codex.Target));
    }
}
