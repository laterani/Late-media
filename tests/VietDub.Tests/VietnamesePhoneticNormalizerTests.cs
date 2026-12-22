using VietDub.Core.Services;
using Xunit;

namespace VietDub.Tests
{
    public class VietnamesePhoneticNormalizerTests
    {
        [Theory]
        [InlineData("ok", "ô kê")]
        [InlineData("okay", "ô kê")]
        [InlineData("video", "vi-đê-ô")]
        [InlineData("Facebook", "Phây-sờ-búc")]
        [InlineData("youtube", "Diu-túp")]
        [InlineData("tiktok", "Tích-tốc")]
        [InlineData("David", "Đê-vít")]
        [InlineData("wifi", "oai-phai")]
        [InlineData("wi-fi", "oai-phai")]
        [InlineData("AI", "A-I")]
        [InlineData("laptop", "láp-tóp")]
        public void NormalizeForTts_TranscribesCommonEnglishWords(string input, string expected)
        {
            var result = VietnamesePhoneticNormalizer.NormalizeForTts(input);
            Assert.Equal(expected, result);
        }

        [Fact]
        public void NormalizeForTts_TranscribesAcronyms()
        {
            // BBC -> Bê-Bê-Xê
            var bbc = VietnamesePhoneticNormalizer.NormalizeForTts("kênh BBC");
            Assert.Contains("Bê-Bê-Xê", bbc);

            // KFC -> Ca-Ép-Xê
            var kfc = VietnamesePhoneticNormalizer.NormalizeForTts("ăn gà KFC");
            Assert.Contains("Ca-Ép-Xê", kfc);

            // FBI -> Ép-Bi-Ai
            var fbi = VietnamesePhoneticNormalizer.NormalizeForTts("đặc vụ FBI");
            Assert.Contains("Ép-Bi-Ai", fbi);
        }

        [Fact]
        public void NormalizeForTts_PreservesVietnameseUppercaseWords()
        {
            // Không được biến từ tiếng Việt in hoa như ANH, EM thành "A-En-Hắt"
            var text = "ANH VÀ EM ĐI CHƠI";
            var result = VietnamesePhoneticNormalizer.NormalizeForTts(text);

            Assert.DoesNotContain("A-En-Hắt", result);
            Assert.Contains("ANH", result);
            Assert.Contains("EM", result);
        }

        [Fact]
        public void NormalizeForTts_HandlesMeasurementsAndSymbols()
        {
            var speed = VietnamesePhoneticNormalizer.NormalizeForTts("tốc độ 100 km/h");
            Assert.Equal("tốc độ 100 ki-lô-mét trên giờ", speed);

            var percent = VietnamesePhoneticNormalizer.NormalizeForTts("đạt 95%");
            Assert.Equal("đạt 95 phần trăm", percent);

            var money = VietnamesePhoneticNormalizer.NormalizeForTts("giá $50");
            Assert.Equal("giá 50 đô la", money);

            var memory = VietnamesePhoneticNormalizer.NormalizeForTts("dung lượng 32 gb");
            Assert.Equal("dung lượng 32 ghi-ga-bai", memory);
        }

        [Fact]
        public void NormalizeForTts_PreservesNormalVietnameseAccents()
        {
            var text = "Hôm nay trời rất đẹp, chúng tôi cùng nhau đi dạo bên bờ hồ.";
            var result = VietnamesePhoneticNormalizer.NormalizeForTts(text);
            Assert.Equal(text, result);
        }

        [Fact]
        public void NormalizeForTts_HandlesMultiWordPhrases()
        {
            var result1 = VietnamesePhoneticNormalizer.NormalizeForTts("Tôi đang ở New York");
            Assert.Contains("Niu Oóc", result1);

            var result2 = VietnamesePhoneticNormalizer.NormalizeForTts("thank you rất nhiều");
            Assert.Contains("cảm ơn", result2);
        }

        [Fact]
        public void NormalizeForTts_HandlesNullOrEmpty()
        {
            Assert.Equal(string.Empty, VietnamesePhoneticNormalizer.NormalizeForTts(null));
            Assert.Equal(string.Empty, VietnamesePhoneticNormalizer.NormalizeForTts("   "));
        }
    }
}
