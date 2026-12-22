namespace VietDub.Core.Models
{
    /// <summary>
    /// Các lựa chọn xử lý khi người dùng đóng ứng dụng trong lúc đang có tiến trình dịch hoặc thuyết minh ngầm.
    /// </summary>
    public enum CloseActionChoice
    {
        SaveAndExit,
        RunInBackground,
        DiscardAndExit,
        Cancel
    }
}
