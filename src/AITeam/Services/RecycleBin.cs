using System.Runtime.InteropServices;
using AITeam.Models;

namespace AITeam.Services;

/// <summary>Đưa file vào Thùng rác của Windows.</summary>
public static class RecycleBin
{
    private const uint Delete = 3;
    private const ushort Silent = 0x4, NoConfirmation = 0x10, AllowUndo = 0x40, NoErrorUi = 0x400, WarnIfPermanent = 0x4000;

    /// <summary>Nếu ổ đĩa không có Thùng rác, Windows sẽ hỏi trước khi xóa hẳn.</summary>
    public static void Send(IReadOnlyList<string> files)
    {
        var operation = new FileOperation
        {
            Function = Delete,
            From = string.Join('\0', files) + "\0\0", // danh sách kết thúc bằng hai ký tự rỗng
            Flags = Silent | NoConfirmation | AllowUndo | NoErrorUi | WarnIfPermanent
        };
        var error = SHFileOperation(ref operation);
        if (error != 0 && !operation.Aborted) throw new ToolException(T($"Không đưa được file vào Thùng rác (mã {error}). Hãy đóng chương trình đang mở file rồi thử lại."));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public nint Window;
        public uint Function;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public nint NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation(ref FileOperation operation);
}
