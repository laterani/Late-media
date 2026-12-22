using System;
using System.Collections.Generic;
using System.Text;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    /// <summary>
    /// Quản lý từ điển thuật ngữ và hồ sơ nhân vật (Glossary & Character Profile).
    /// Tổng hợp thành chỉ thị prompt chặt chẽ để mô hình LLM dịch đúng xưng hô và thuật ngữ nhất quán.
    /// </summary>
    public static class GlossaryManager
    {
        public static string BuildPromptInstructions(GlossaryPackage? package, string? customGlossaryText = null)
        {
            var sb = new StringBuilder();

            // 1. Hồ sơ nhân vật & Cách xưng hô
            if (package != null && package.Characters.Count > 0)
            {
                sb.AppendLine("### QUY TẮC NHÂN VẬT & CÁCH XƯNG HÔ (BẮT BUỘC TUÂN THỦ NHẤT QUÁN TOÀN BỘ VIDEO):");
                foreach (var c in package.Characters)
                {
                    string genderStr = c.Gender switch
                    {
                        CharacterGender.Male => "Nam",
                        CharacterGender.Female => "Nữ",
                        _ => "Trung tính"
                    };

                    sb.Append($"- Nhân vật \"{c.Name}\" (Giới tính: {genderStr}");
                    if (!string.IsNullOrWhiteSpace(c.Role)) sb.Append($", Vai trò: {c.Role}");
                    sb.Append("): ");

                    var parts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(c.PronounSelf)) parts.Add($"Xưng là \"{c.PronounSelf}\"");
                    if (!string.IsNullOrWhiteSpace(c.CallingOthers)) parts.Add($"Gọi người khác là \"{c.CallingOthers}\"");
                    if (!string.IsNullOrWhiteSpace(c.Notes)) parts.Add($"Ghi chú: {c.Notes}");

                    sb.AppendLine(string.Join(", ", parts) + ".");
                }
                sb.AppendLine();
            }

            // 2. Từ điển thuật ngữ cố định
            var termEntries = new List<string>();
            if (package != null && package.Terms.Count > 0)
            {
                foreach (var t in package.Terms)
                {
                    termEntries.Add($"\"{t.SourceTerm}\" -> \"{t.TargetTerm}\"");
                }
            }

            // Gộp thêm chuỗi thuật ngữ tự do nếu người dùng nhập tay
            if (!string.IsNullOrWhiteSpace(customGlossaryText))
            {
                var lines = customGlossaryText.Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var line in lines)
                {
                    string trimmed = line.Trim();
                    if (!string.IsNullOrEmpty(trimmed) && !termEntries.Contains(trimmed))
                    {
                        termEntries.Add(trimmed);
                    }
                }
            }

            if (termEntries.Count > 0)
            {
                sb.AppendLine("### TỪ ĐIỂN THUẬT NGỮ & TÊN RIÊNG (DỊCH ĐÚNG NGUYÊN NGHĨA THEO BẢNG DƯỚI ĐÂY):");
                foreach (var entry in termEntries)
                {
                    sb.AppendLine($"- {entry}");
                }
                sb.AppendLine();
            }

            return sb.ToString().TrimEnd();
        }

        public static string ApplySimpleTermReplacements(string translatedText, GlossaryPackage? package)
        {
            if (string.IsNullOrWhiteSpace(translatedText) || package == null || package.Terms.Count == 0)
            {
                return translatedText;
            }

            string result = translatedText;
            foreach (var term in package.Terms)
            {
                if (string.IsNullOrWhiteSpace(term.SourceTerm) || string.IsNullOrWhiteSpace(term.TargetTerm)) continue;

                var comparison = term.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                result = result.Replace(term.SourceTerm, term.TargetTerm, comparison);
            }

            return result;
        }
    }
}
