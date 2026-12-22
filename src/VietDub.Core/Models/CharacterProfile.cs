using System;
using System.Collections.Generic;

namespace VietDub.Core.Models
{
    public enum CharacterGender
    {
        Male,
        Female,
        Neutral,
        Unknown
    }

    /// <summary>
    /// Hồ sơ nhân vật để chỉ định cách xưng hô và dịch thuật nhất quán trong toàn bộ video.
    /// </summary>
    public class CharacterProfile
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = string.Empty;
        public CharacterGender Gender { get; set; } = CharacterGender.Neutral;
        public string Role { get; set; } = string.Empty; // Ví dụ: Nhân vật chính, Giáo sư, Bác sĩ, Kẻ thù
        public string PronounSelf { get; set; } = string.Empty; // Xưng: tôi, anh, em, chú, tao, tớ...
        public string CallingOthers { get; set; } = string.Empty; // Gọi người khác: anh, chị, bạn, cậu, mày...
        public string Notes { get; set; } = string.Empty; // Ghi chú đặc điểm phát âm, tính cách
    }

    /// <summary>
    /// Mục từ điển thuật ngữ cố định (Glossary Entry).
    /// </summary>
    public class GlossaryEntry
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string SourceTerm { get; set; } = string.Empty;
        public string TargetTerm { get; set; } = string.Empty;
        public string Category { get; set; } = "Chung"; // Tên riêng, Địa danh, Thuật ngữ khoa học, Kỹ thuật
        public bool CaseSensitive { get; set; } = false;
        public string Notes { get; set; } = string.Empty;
    }

    /// <summary>
    /// Gói chứa danh sách nhân vật và từ điển thuật ngữ cho một dự án.
    /// </summary>
    public class GlossaryPackage
    {
        public List<CharacterProfile> Characters { get; set; } = new();
        public List<GlossaryEntry> Terms { get; set; } = new();
    }
}
