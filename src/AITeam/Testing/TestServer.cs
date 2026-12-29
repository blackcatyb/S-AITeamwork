using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AITeam.Models;
using AITeam.Services;

namespace AITeam.Testing;

/// <summary>Kết quả của một thao tác: lời báo cho AI, có thể kèm ảnh chụp cửa sổ.</summary>
public sealed record TestReply(string Text, byte[]? Png = null);

/// <summary>Sản phẩm đang được thử. Tách riêng để kiểm thử phần trao đổi mà không mở cửa sổ.</summary>
public interface ITestedApp : IDisposable
{
    TestReply Open(string target);
    TestReply Screenshot();
    TestReply ListElements();
    TestReply Click(int x, int y, bool twice);
    TestReply Type(string text);
    TestReply Press(string key);
    TestReply Scroll(int x, int y, int steps);
    TestReply Close();
}

/// <summary>
/// Nhóm công cụ kiểm thử dành cho AI, theo giao thức MCP qua stdin và stdout. CLI của hãng tự mở chương trình này
/// bằng tham số --test-app, và nó tắt cùng CLI. Mọi giới hạn an toàn nằm ở TestedApp.
/// </summary>
public sealed class TestServer(ITestedApp app)
{
    public const string Argument = "--test-app", TempArgument = "--test-temp";

    /// <summary>Lệnh mà CLI phải chạy để có nhóm công cụ này.</summary>
    public static (string File, List<string> Arguments) Command(string folder, string temp)
    {
        var file = Environment.ProcessPath!;
        // Bản đang phát triển chạy bằng "dotnet S-AITeamwork.dll", nên phải kèm tên file .dll.
        List<string> first = Path.GetFileNameWithoutExtension(file).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? [Path.GetFullPath(Environment.GetCommandLineArgs()[0])] : [];
        return (file, [.. first, Argument, folder, TempArgument, temp]);
    }

    public static async Task RunAsync(string folder, string temp)
    {
        using var app = new TestedApp(folder, temp);
        await new TestServer(app).RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput());
    }

    public async Task RunAsync(Stream input, Stream output)
    {
        using var reader = new StreamReader(input, new UTF8Encoding(false));
        await using var writer = new StreamWriter(output, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        while (await reader.ReadLineAsync() is { } line)
            if (Answer(line) is { } reply) await writer.WriteLineAsync(reply.ToJsonString());
    }

    /// <summary>Trả về null với thông báo, vì giao thức không cho trả lời.</summary>
    private JsonObject? Answer(string line)
    {
        if (!JsonLines.TryParse(line, out var json) || json.Get("id") is not { } id) return null;
        var reply = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = JsonNode.Parse(id.GetRawText()) };
        var parameters = json.Get("params") ?? default;
        switch (json.GetText("method"))
        {
            case "initialize":
                reply["result"] = new JsonObject
                {
                    ["protocolVersion"] = parameters.GetText("protocolVersion") ?? "2025-06-18",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = PromptTemplates.TestToolsName, ["version"] = AboutInfo.Version }
                };
                break;
            case "ping":
                reply["result"] = new JsonObject();
                break;
            case "tools/list":
                reply["result"] = new JsonObject { ["tools"] = JsonNode.Parse(Tools) };
                break;
            case "tools/call":
                reply["result"] = Call(parameters.GetText("name"), parameters.Get("arguments") ?? default);
                break;
            default:
                reply["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Không có lệnh này." };
                break;
        }
        return reply;
    }

    private JsonObject Call(string? name, JsonElement input)
    {
        int Number(string field) => (int)Math.Clamp(input.GetNumber(field) ?? throw new ToolException($"Thiếu \"{field}\"."), -100_000, 100_000);
        string Text(string field) => input.GetText(field) ?? throw new ToolException($"Thiếu \"{field}\".");
        try
        {
            var reply = name switch
            {
                "open_app" => app.Open(Text("target")),
                "screenshot" => app.Screenshot(),
                "list_elements" => app.ListElements(),
                "click" => app.Click(Number("x"), Number("y"), input.Get("double") is { ValueKind: JsonValueKind.True }),
                "type_text" => app.Type(Text("text")),
                "press_key" => app.Press(Text("key")),
                "scroll" => app.Scroll(Number("x"), Number("y"), Number("steps")),
                "close_app" => app.Close(),
                _ => throw new ToolException($"Không có công cụ {name}.")
            };
            var content = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = reply.Text });
            if (reply.Png is { } png) content.Add(new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(png), ["mimeType"] = "image/png" });
            return new JsonObject { ["content"] = content };
        }
        catch (Exception e) // lỗi của một thao tác được trả cho AI đọc, không làm tắt cả nhóm công cụ
        {
            return new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = e.Message }), ["isError"] = true };
        }
    }

    private const string Tools = """
        [
          { "name": "open_app", "description": "Mở sản phẩm để thử, thay cho sản phẩm đang mở. Chỉ nhận file .html, .htm hoặc .exe trong thư mục dự án, hoặc trang http://localhost.",
            "inputSchema": { "type": "object", "properties": { "target": { "type": "string", "description": "Đường dẫn tương đối như index.html, hoặc http://localhost:8000/" } }, "required": ["target"] } },
          { "name": "screenshot", "description": "Chụp cửa sổ sản phẩm. Tọa độ của click và scroll là điểm ảnh trong ảnh này.",
            "annotations": { "readOnlyHint": true }, "inputSchema": { "type": "object", "properties": {} } },
          { "name": "list_elements", "description": "Liệt kê các nút, ô nhập và chữ đang hiện, kèm tọa độ ở giữa để bấm.",
            "annotations": { "readOnlyHint": true }, "inputSchema": { "type": "object", "properties": {} } },
          { "name": "click", "description": "Bấm chuột trái vào cửa sổ sản phẩm.",
            "inputSchema": { "type": "object", "properties": { "x": { "type": "integer" }, "y": { "type": "integer" }, "double": { "type": "boolean", "description": "Bấm đúp" } }, "required": ["x", "y"] } },
          { "name": "type_text", "description": "Gõ chữ vào chỗ đang có con trỏ. Bấm vào ô nhập trước.",
            "inputSchema": { "type": "object", "properties": { "text": { "type": "string" } }, "required": ["text"] } },
          { "name": "press_key", "description": "Bấm một phím: enter, tab, escape, space, backspace, delete, up, down, left, right, home, end, pageup, pagedown, f1 đến f11, một chữ hoặc số, hoặc ctrl+a, ctrl+z, ctrl+y.",
            "inputSchema": { "type": "object", "properties": { "key": { "type": "string" } }, "required": ["key"] } },
          { "name": "scroll", "description": "Lăn chuột tại một điểm. steps dương là cuộn xuống, âm là cuộn lên.",
            "inputSchema": { "type": "object", "properties": { "x": { "type": "integer" }, "y": { "type": "integer" }, "steps": { "type": "integer" } }, "required": ["x", "y", "steps"] } },
          { "name": "close_app", "description": "Đóng sản phẩm đang thử.", "inputSchema": { "type": "object", "properties": {} } }
        ]
        """;
}
