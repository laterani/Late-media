using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace VietDub.Core.Services
{
    /// <summary>
    /// Bộ chuẩn hóa và phiên âm từ tiếng Anh, từ mượn, từ viết tắt và ký hiệu sang tiếng Việt
    /// giúp bộ đọc Piper TTS tiếng Việt phát âm mượt mà, chính xác, không bị câm tiếng hay ngắt quãng.
    /// </summary>
    public static class VietnamesePhoneticNormalizer
    {
        // Bảng phiên âm chữ cái Latinh viết hoa
        private static readonly Dictionary<char, string> SingleLetterPronunciations = new()
        {
            { 'A', "A" }, { 'B', "Bê" }, { 'C', "Xê" }, { 'D', "Đê" }, { 'E', "E" },
            { 'F', "Ép" }, { 'G', "Gờ" }, { 'H', "Hắt" }, { 'I', "I" }, { 'J', "Giai" },
            { 'K', "Ca" }, { 'L', "E-lờ" }, { 'M', "Em" }, { 'N', "En" }, { 'O', "O" },
            { 'P', "Pê" }, { 'Q', "Quy" }, { 'R', "E-rờ" }, { 'S', "Ét" }, { 'T', "Tê" },
            { 'U', "U" }, { 'V', "Vê" }, { 'W', "Vê-kép" }, { 'X', "Ích" }, { 'Y', "I-dài" }, { 'Z', "Dét" }
        };

        // Danh sách từ tiếng Việt viết hoa không có dấu để tránh bị tách từng chữ cái như acronym
        private static readonly HashSet<string> VietnameseWordsUpper = new(StringComparer.OrdinalIgnoreCase)
        {
            "ANH", "EM", "CON", "CHA", "ME", "BO", "BA", "MA", "ONG", "CO", "CHU", "BAC",
            "TOI", "TA", "MINH", "CHUNG", "DI", "DEN", "VE", "CHO", "XEM", "NGHE", "NOI",
            "LAM", "AN", "UONG", "NGU", "NAM", "NU", "NGAY", "DEM", "GIO", "PHUT", "GIAY",
            "THANG", "VI", "SAO", "KHI", "NAO", "DAU", "DAY", "DO", "NHA", "CUA", "TRUONG",
            "LOP", "BAN", "BE", "TIEN", "BAC", "TAY", "CHAN", "MAT", "MUI", "MIENG", "LONG",
            "YEU", "THUONG", "GHET", "VUI", "BUON", "LO", "SO", "VANG", "KHONG", "CO",
            "DUOC", "ROI", "CHUA", "VA", "VOI", "NHUNG", "MA", "NHO", "LON", "CAO", "THAP",
            "NHAN", "VAT", "VIET", "HAI", "BA", "BON", "MOT", "SAU", "BAY", "TAM", "CHIN", "MUOI",
            "BAC", "TRUNG", "NAM", "TAY", "DONG", "TREN", "DUOI", "TRONG", "NGOAI", "TRUOC", "SAU"
        };

        // Từ điển từ mượn tiếng Anh phổ biến trong phim, video, công nghệ và đời sống
        private static readonly Dictionary<string, string> EnglishWordDictionary = new(StringComparer.OrdinalIgnoreCase)
        {
            // Giao tiếp thông dụng
            { "ok", "ô kê" },
            { "okay", "ô kê" },
            { "o.k", "ô kê" },
            { "yes", "dép" },
            { "yeah", "de" },
            { "yep", "dép" },
            { "no", "nô" },
            { "nope", "nốp" },
            { "hi", "hai" },
            { "hello", "hê-lô" },
            { "hey", "hây" },
            { "bye", "bai" },
            { "goodbye", "gút-bai" },
            { "sorry", "xo-ri" },
            { "thanks", "thenh-s" },
            { "thank", "thenh" },
            { "welcome", "oen-cơm" },
            { "please", "p-lít" },
            { "pls", "p-lít" },
            { "wow", "oao" },
            { "omg", "ô-em-gi" },
            { "cool", "cun" },
            { "hot", "hót" },
            { "pro", "prô" },
            { "vip", "víp" },
            { "boss", "sếp" },
            { "baby", "bây-bi" },
            { "girl", "gơ" },
            { "boy", "boi" },
            { "man", "men" },
            { "fan", "phan" },
            { "fans", "phan" },
            { "idol", "ai-đần" },
            { "team", "tim" },
            { "club", "câu lạc bộ" },

            // Công nghệ, Mạng xã hội, Máy tính, Điện thoại
            { "ai", "A-I" },
            { "video", "vi-đê-ô" },
            { "videos", "vi-đê-ô" },
            { "audio", "ô-đi-ô" },
            { "clip", "cờ-líp" },
            { "clips", "cờ-líp" },
            { "game", "gêm" },
            { "games", "gêm" },
            { "gamer", "gêm-mơ" },
            { "gamers", "gêm-mơ" },
            { "gameplay", "gêm-p-lây" },
            { "view", "viu" },
            { "views", "viu" },
            { "like", "lai" },
            { "likes", "lai" },
            { "share", "se" },
            { "shares", "se" },
            { "sub", "sắp" },
            { "subs", "sắp" },
            { "subscribe", "đăng ký" },
            { "subscriber", "người đăng ký" },
            { "subscribers", "người đăng ký" },
            { "stream", "xờ-trim" },
            { "streamer", "xờ-tri-mơ" },
            { "livestream", "lai-xờ-trim" },
            { "live", "lai" },
            { "online", "on-lai" },
            { "offline", "ọp-phai" },
            { "link", "linh" },
            { "links", "linh" },
            { "app", "áp" },
            { "apps", "áp" },
            { "web", "oép" },
            { "website", "trang oép" },
            { "internet", "in-tơ-nét" },
            { "wifi", "oai-phai" },
            { "wi-fi", "oai-phai" },
            { "chat", "chát" },
            { "call", "côn" },
            { "check", "chếch" },
            { "click", "cờ-lích" },
            { "copy", "cóp-pi" },
            { "file", "phai" },
            { "files", "phai" },
            { "post", "bài đăng" },
            { "posts", "bài đăng" },
            { "comment", "bình luận" },
            { "comments", "bình luận" },
            { "status", "trạng thái" },
            { "story", "xờ-to-ri" },
            { "reel", "riu" },
            { "reels", "riu" },
            { "short", "xọt" },
            { "shorts", "xọt" },
            { "feed", "phít" },
            { "block", "chặn" },
            { "follow", "theo dõi" },
            { "follower", "người theo dõi" },
            { "followers", "người theo dõi" },
            { "unfollow", "bỏ theo dõi" },
            { "report", "báo cáo" },
            { "inbox", "in-bốc" },
            { "ib", "in-bốc" },
            { "rep", "trả lời" },
            { "spam", "xờ-pam" },
            { "scam", "lừa đảo" },
            { "scammer", "kẻ lừa đảo" },
            { "vlog", "vơ-lốc" },
            { "vlogger", "vơ-lốc-gơ" },
            { "review", "ri-viu" },
            { "reviewer", "ri-viu-ơ" },
            { "reaction", "ri-ác-sơn" },
            { "trailer", "đoạn giới thiệu" },
            { "teaser", "đoạn trích" },
            { "camera", "máy ảnh" },
            { "cameraman", "quay phim" },
            { "tv", "ti-vi" },
            { "pc", "pi-xi" },
            { "laptop", "láp-tóp" },
            { "smartphone", "điện thoại thông minh" },
            { "phone", "phôn" },
            { "pass", "pát" },
            { "password", "mật khẩu" },
            { "code", "mã" },
            { "bug", "bắc" },
            { "fix", "phích" },
            { "test", "tét" },
            { "tester", "người thử nghiệm" },
            { "developer", "lập trình viên" },
            { "dev", "lập trình viên" },
            { "hacker", "hách-cơ" },
            { "server", "máy chủ" },
            { "client", "máy khách" },
            { "data", "đa-ta" },
            { "system", "hệ thống" },
            { "user", "du-sơ" },
            { "admin", "át-min" },
            { "group", "nhóm" },
            { "page", "trang" },
            { "bot", "bót" },
            { "auto", "tự động" },
            { "smart", "xờ-mát" },
            { "fast", "nhanh" },
            { "slow", "chậm" },
            { "update", "cập nhật" },
            { "delete", "xóa" },
            { "remove", "gỡ bỏ" },
            { "cancel", "hủy" },
            { "save", "lưu" },
            { "download", "tải xuống" },
            { "upload", "tải lên" },
            { "install", "cài đặt" },
            { "start", "bắt đầu" },
            { "stop", "dừng lại" },
            { "reset", "khởi động lại" },
            { "login", "đăng nhập" },
            { "logout", "đăng xuất" },
            { "account", "tài khoản" },
            { "profile", "hồ sơ" },
            { "avatar", "ảnh đại diện" },

            // Thương hiệu & Nền tảng
            { "facebook", "Phây-sờ-búc" },
            { "fb", "Ép-Bê" },
            { "google", "Gúc-gồ" },
            { "gg", "Gờ-Gờ" },
            { "youtube", "Diu-túp" },
            { "yt", "I-Tê" },
            { "tiktok", "Tích-tốc" },
            { "instagram", "In-xờ-ta-gram" },
            { "insta", "In-xờ-ta" },
            { "twitter", "Tơ-wít-tơ" },
            { "telegram", "Te-le-gram" },
            { "discord", "Đít-coóc" },
            { "zalo", "Da-lô" },
            { "shopee", "Sô-pi" },
            { "lazada", "La-da-đa" },
            { "apple", "Áp-pồ" },
            { "microsoft", "Mai-crô-xóp" },
            { "windows", "Uyn-đâu" },
            { "android", "An-đroi" },
            { "ios", "Ai-Ô-Ét" },
            { "iphone", "Ai-phôn" },
            { "ipad", "Ai-pát" },
            { "macbook", "Mác-búk" },
            { "netflix", "Nét-phờ-lích" },
            { "spotify", "Xpót-ti-phai" },
            { "samsung", "Sam-sung" },
            { "sony", "Sô-ni" },
            { "xiaomi", "Mì-xào" },
            { "tesla", "Tét-la" },
            { "nike", "Nai-kì" },
            { "adidas", "A-đi-đát" },
            { "starbucks", "Xì-tai-bấc" },
            { "kfc", "Ca-Ép-Xê" },
            { "coca", "Cô-ca" },
            { "pepsi", "Pép-si" },

            // Gaming & Thể thao điện tử
            { "solo", "sô-lô" },
            { "rank", "ranh" },
            { "level", "cấp độ" },
            { "skill", "kỹ năng" },
            { "combo", "com-bô" },
            { "highlight", "điểm nhấn" },
            { "win", "thắng" },
            { "lose", "thua" },
            { "kill", "hạ gục" },
            { "dead", "bị hạ" },
            { "match", "trận đấu" },
            { "round", "hiệp đấu" },
            { "stage", "màn chơi" },
            { "bosses", "trùm" },
            { "item", "vật phẩm" },
            { "items", "vật phẩm" },
            { "weapon", "vũ khí" },
            { "gun", "súng" },
            { "sword", "kiếm" },
            { "shield", "khiên" },
            { "armor", "giáp" },
            { "hp", "máu" },
            { "mana", "ma-na" },
            { "tank", "đỡ đòn" },
            { "buff", "tăng sức mạnh" },
            { "nerf", "giảm sức mạnh" },

            // Thương mại, Công việc & Đời sống
            { "shop", "cửa hàng" },
            { "store", "cửa hàng" },
            { "ship", "giao hàng" },
            { "shipper", "người giao hàng" },
            { "order", "đặt hàng" },
            { "sale", "giảm giá" },
            { "deal", "giá hời" },
            { "voucher", "phiếu giảm giá" },
            { "bill", "hóa đơn" },
            { "card", "thẻ" },
            { "cash", "tiền mặt" },
            { "bank", "ngân hàng" },
            { "brand", "thương hiệu" },
            { "logo", "lô-gô" },
            { "design", "thiết kế" },
            { "staff", "nhân viên" },
            { "manager", "quản lý" },
            { "director", "đạo diễn" },
            { "producer", "nhà sản xuất" },
            { "leader", "trưởng nhóm" },
            { "coach", "huấn luyện viên" },
            { "doctor", "bác sĩ" },
            { "master", "bậc thầy" },
            { "hero", "anh hùng" },
            { "super", "siêu" },
            { "star", "ngôi sao" },
            { "king", "vua" },
            { "queen", "nữ hoàng" },
            { "music", "âm nhạc" },
            { "party", "bữa tiệc" },
            { "show", "buổi diễn" },
            { "tour", "chuyến du lịch" },
            { "taxi", "tắc-xi" },
            { "bus", "xe buýt" },
            { "hotel", "khách sạn" },
            { "deadline", "hạn chót" },
            { "meeting", "cuộc họp" },
            { "project", "dự án" },
            { "concept", "ý tưởng" },
            { "style", "phong cách" },
            { "trend", "xu hướng" },
            { "fashion", "thời trang" },
            { "model", "người mẫu" },
            { "makeup", "trang điểm" },
            { "drone", "đơ-rôn" },
            { "setup", "sắp xếp" },
            { "decor", "trang trí" },
            { "scandal", "bê bối" },
            { "drama", "kịch tính" },
            { "police", "cảnh sát" },
            { "mission", "nhiệm vụ" },
            { "target", "mục tiêu" },

            // Tên riêng nhân vật phổ biến
            { "david", "Đê-vít" },
            { "john", "Giôn" },
            { "peter", "Pi-tơ" },
            { "mary", "Me-ri" },
            { "tom", "Tom" },
            { "sam", "Sam" },
            { "alex", "A-lếch" },
            { "michael", "Mai-cơn" },
            { "james", "Giêm-x" },
            { "jack", "Giắc" },
            { "lisa", "Li-sa" },
            { "anna", "An-na" },
            { "tony", "Tô-ni" },
            { "steve", "Xti-vơ" },
            { "mark", "Mác" },
            { "elon", "I-lông" },

            // Địa danh phổ biến
            { "new york", "Niu Oóc" },
            { "london", "Luân Đôn" },
            { "paris", "Pa-ri" },
            { "tokyo", "Tô-ki-ô" },
            { "washington", "Oa-sinh-tơn" },

            // Từ viết tắt quốc tế
            { "fbi", "Ép-Bi-Ai" },
            { "cia", "Xi-Ai-Ây" },
            { "ceo", "Xi-I-Ô" },
            { "cfo", "Xi-Ép-Ô" },
            { "cto", "Xi-Tê-Ô" },
            { "cpu", "Xi-Pi-U" },
            { "gpu", "Gờ-Pu" },
            { "ram", "Ram" },
            { "rom", "Rom" },
            { "usb", "U-Ét-Bê" },
            { "sim", "Sim" },
            { "pin", "Pin" },
            { "gps", "Gờ-Pê-Ét" },
            { "sms", "Ét-Em-Ét" },
            { "atm", "A-Tê-Em" },
            { "iq", "Ai-Kiu" },
            { "eq", "I-Kiu" },
            { "dna", "Đê-En-A" },
            { "who", "Đúp-lê-hắt-ô" },
            { "unesco", "U-Nét-Xcô" },
            { "nasa", "Na-Sa" },
            { "covid", "Cô-vít" },
            { "4g", "Bốn Gờ" },
            { "5g", "Năm Gờ" },
            { "4k", "Bốn Ca" },
            { "hd", "Hát-Đê" },
            { "fps", "Ép-Pê-Ét" },
            { "pr", "Pê-E-rờ" },
            { "kol", "Ca-Ô-En" },
            { "kpi", "Ca-Pê-I" },
            { "id", "Ai-Đi" },
            { "qr", "Ciu-Rờ" },
            { "sos", "Ép-Ô-Ép" },
            { "usa", "U-Ét-A" },
            { "uk", "U-Ca" },
            { "bmw", "Bê-Em-Đúp" },
            { "mcu", "Em-Xi-U" }
        };

        // Regex đơn vị đo lường và ký hiệu đặc biệt
        private static readonly (Regex Pattern, string Replacement)[] UnitReplacements = new[]
        {
            (new Regex(@"\b(\d+)\s*km/h\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "$1 ki-lô-mét trên giờ"),
            (new Regex(@"\b(\d+)\s*km\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "$1 ki-lô-mét"),
            (new Regex(@"\b(\d+)\s*m/s\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "$1 mét trên giây"),
            (new Regex(@"\b(\d+)\s*cm\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "$1 xen-ti-mét"),
            (new Regex(@"\b(\d+)\s*mm\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "$1 mi-li-mét"),
            (new Regex(@"\b(\d+)\s*kg\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "$1 ki-lô-gam"),
            (new Regex(@"\b(\d+)\s*g\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "$1 gam"),
            (new Regex(@"\b(\d+)\s*ml\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "$1 mi-li-lít"),
            (new Regex(@"\b(\d+)\s*tb\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "$1 tê-ra-bai"),
            (new Regex(@"\b(\d+)\s*gb\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "$1 ghi-ga-bai"),
            (new Regex(@"\b(\d+)\s*mb\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "$1 mê-ga-bai"),
            (new Regex(@"\b(\d+)\s*kb\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "$1 ki-lô-bai"),
            (new Regex(@"\b(\d+)\s*°c\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "$1 độ C"),
            (new Regex(@"\b(\d+)\s*%", RegexOptions.Compiled), "$1 phần trăm"),
            (new Regex(@"\$(\d+)", RegexOptions.Compiled), "$1 đô la"),
            (new Regex(@"€(\d+)", RegexOptions.Compiled), "$1 ơ rô"),
            (new Regex(@"£(\d+)", RegexOptions.Compiled), "$1 bảng anh")
        };

        // Tokenizer khớp các từ Latinh (kèm số nếu có như 4G, 5G, 4K)
        private static readonly Regex WordTokenRegex = new(@"\b[a-zA-Z0-9]+\b", RegexOptions.Compiled);
        private static readonly Regex AllCapsRegex = new(@"^[A-Z]{2,5}$", RegexOptions.Compiled);
        private static readonly Regex SingleLetterWordRegex = new(@"\b([A-Z])\b", RegexOptions.Compiled);

        /// <summary>
        /// Chuẩn hóa và phiên âm văn bản sang định dạng thuần âm vị tiếng Việt cho Piper TTS.
        /// Tự động xử lý URL, email, số thập phân, ký hiệu đặc biệt, từ viết tắt và từ mượn tiếng Anh.
        /// </summary>
        public static string NormalizeForTts(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            string result = text;

            // 0. Chuẩn hóa URL & Email
            result = Regex.Replace(result, @"https?://[^\s]+", "đường dẫn oép", RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\bwww\.[^\s]+", "đường dẫn oép", RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\b([a-zA-Z0-9_\.\-]+)@([a-zA-Z0-9_\-]+)\.([a-zA-Z]{2,5})\b", "$1 a còng $2 chấm $3", RegexOptions.IgnoreCase);

            // Chuẩn hóa số thập phân & số La Mã
            result = Regex.Replace(result, @"\b(\d+)\.(\d+)\b", "$1 phẩy $2");
            result = Regex.Replace(result, @"\b(\d+),(\d+)\b", "$1 phẩy $2");
            result = Regex.Replace(result, @"\b(phần|tập|chương|thế kỷ)\s+I\b", "$1 một", RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\b(phần|tập|chương|thế kỷ)\s+II\b", "$1 hai", RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\b(phần|tập|chương|thế kỷ)\s+III\b", "$1 ba", RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\b(phần|tập|chương|thế kỷ)\s+IV\b", "$1 bốn", RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\b(phần|tập|chương|thế kỷ)\s+V\b", "$1 năm", RegexOptions.IgnoreCase);

            // Chuẩn hóa ký hiệu đặc biệt & dấu câu
            result = result.Replace("&", " và ")
                           .Replace("@", " a còng ")
                           .Replace("+", " cộng ")
                           .Replace("=", " bằng ")
                           .Replace("(", ", ")
                           .Replace(")", ", ")
                           .Replace("[", ", ")
                           .Replace("]", ", ");

            // 1. Chuẩn hóa các đơn vị đo lường và ký hiệu tiền tệ / phần trăm
            foreach (var (pattern, replacement) in UnitReplacements)
            {
                result = pattern.Replace(result, replacement);
            }

            // 2. Thay thế các cụm từ tiếng Anh đa từ phổ biến
            result = Regex.Replace(result, @"\bnew\s+york\b", "Niu Oóc", RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\bthank\s+you\b", "cảm ơn", RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\bwi[- ]?fi\b", "oai-phai", RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\bo\.k\.?\b", "ô kê", RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\bcheck[- ]in\b", "chếch-in", RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\bcheck[- ]out\b", "chếch-ao", RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"\bmake[- ]up\b", "trang điểm", RegexOptions.IgnoreCase);

            // 3. Quét từng token từ để tra cứu từ điển phiên âm tiếng Việt
            result = WordTokenRegex.Replace(result, match =>
            {
                string word = match.Value;

                // Nếu có trong từ điển phiên âm tiếng Anh
                if (EnglishWordDictionary.TryGetValue(word, out string? phonetic))
                {
                    return phonetic;
                }

                // Nếu là từ viết tắt chữ hoa 2-5 ký tự (như BBC, KFC, FBI, MIT, UNESCO...)
                if (AllCapsRegex.IsMatch(word))
                {
                    // Tránh tách các từ tiếng Việt viết hoa không dấu như ANH, EM, CON, TOI, CHUNG...
                    if (VietnameseWordsUpper.Contains(word))
                    {
                        return word;
                    }

                    // Tách và phiên âm từng chữ cái cho từ viết tắt
                    var sbLetters = new StringBuilder();
                    for (int i = 0; i < word.Length; i++)
                    {
                        char c = word[i];
                        if (SingleLetterPronunciations.TryGetValue(c, out string? letterSound))
                        {
                            if (sbLetters.Length > 0) sbLetters.Append("-");
                            sbLetters.Append(letterSound);
                        }
                        else
                        {
                            sbLetters.Append(c);
                        }
                    }
                    return sbLetters.ToString();
                }

                return word;
            });

            // 4. Phiên âm các chữ cái Latinh viết hoa đứng độc lập (như "phương án A", "nhóm B", "kế hoạch C")
            result = SingleLetterWordRegex.Replace(result, match =>
            {
                char c = match.Value[0];
                if (SingleLetterPronunciations.TryGetValue(c, out string? sound))
                {
                    return sound;
                }
                return match.Value;
            });

            // 5. Làm sạch khoảng trắng thừa
            result = Regex.Replace(result, @"\s{2,}", " ").Trim();

            return result;
        }

        /// <summary>
        /// Tự động tách câu văn quá dài thành các phân đoạn ngắn tự nhiên dựa theo dấu câu và liên từ
        /// để bộ đọc Piper TTS không bị hụt hơi hoặc nói quá dồn dập.
        /// </summary>
        public static List<string> SplitLongSentence(string text, int maxCharacters = 120)
        {
            var results = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return results;

            string clean = text.Trim();
            if (clean.Length <= maxCharacters)
            {
                results.Add(clean);
                return results;
            }

            // Tách theo các dấu ngắt câu mạnh: . ; : ! ?
            var strongSplits = Regex.Split(clean, @"(?<=[.;:!?])\s+");
            foreach (var part in strongSplits)
            {
                if (string.IsNullOrWhiteSpace(part)) continue;

                if (part.Length <= maxCharacters)
                {
                    results.Add(part.Trim());
                }
                else
                {
                    // Tách theo dấu phẩy hoặc liên từ: , và, nhưng, hoặc, vì
                    var commaSplits = Regex.Split(part, @"(?<=,)\s+|\s+(?=(và|nhưng|hoặc|vì|tuy nhiên)\s+)");
                    var current = new StringBuilder();

                    foreach (var sub in commaSplits)
                    {
                        if (string.IsNullOrWhiteSpace(sub)) continue;

                        if (current.Length + sub.Length + 1 <= maxCharacters)
                        {
                            if (current.Length > 0) current.Append(" ");
                            current.Append(sub.Trim());
                        }
                        else
                        {
                            if (current.Length > 0)
                            {
                                results.Add(current.ToString());
                                current.Clear();
                            }

                            if (sub.Length <= maxCharacters)
                            {
                                current.Append(sub.Trim());
                            }
                            else
                            {
                                // Tách theo từ nếu vẫn quá dài
                                var words = sub.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                                foreach (var w in words)
                                {
                                    if (current.Length + w.Length + 1 <= maxCharacters)
                                    {
                                        if (current.Length > 0) current.Append(" ");
                                        current.Append(w);
                                    }
                                    else
                                    {
                                        if (current.Length > 0)
                                        {
                                            results.Add(current.ToString());
                                            current.Clear();
                                        }
                                        current.Append(w);
                                    }
                                }
                            }
                        }
                    }

                    if (current.Length > 0)
                    {
                        results.Add(current.ToString());
                    }
                }
            }

            return results.Where(r => !string.IsNullOrWhiteSpace(r)).ToList();
        }
    }
}
