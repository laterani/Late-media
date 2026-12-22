using System;
using System.IO;
using System.Windows.Media;
using VietDub.Core.Services;

namespace VietDub.WPF.Services
{
    /// <summary>
    /// Bộ phát âm thanh dùng MediaPlayer của WPF (PresentationCore), bọc qua giao diện IAudioPlayer.
    /// </summary>
    public sealed class WpfAudioPlayer : IAudioPlayer
    {
        private readonly MediaPlayer _player = new();
        private bool _isPlaying;

        public event EventHandler? MediaEnded;
        public event EventHandler<Exception>? MediaFailed;

        public WpfAudioPlayer()
        {
            _player.MediaEnded += (s, e) =>
            {
                _isPlaying = false;
                MediaEnded?.Invoke(this, EventArgs.Empty);
            };

            _player.MediaFailed += (s, e) =>
            {
                _isPlaying = false;
                MediaFailed?.Invoke(this, e.ErrorException ?? new Exception("Lỗi phát tệp âm thanh trong MediaPlayer."));
            };
        }

        public double Volume
        {
            get => _player.Volume;
            set => _player.Volume = Math.Clamp(value, 0.0, 1.0);
        }

        public double SpeedRatio
        {
            get => _player.SpeedRatio;
            set => _player.SpeedRatio = Math.Clamp(value, 0.1, 10.0);
        }

        public TimeSpan Position
        {
            get => _player.Position;
            set => _player.Position = value;
        }

        public bool IsPlaying => _isPlaying;

        public void Open(string filePath)
        {
            _isPlaying = false;
            _player.Open(new Uri(Path.GetFullPath(filePath)));
        }

        public void Play()
        {
            _player.Play();
            _isPlaying = true;
        }

        public void Pause()
        {
            _player.Pause();
            _isPlaying = false;
        }

        public void Stop()
        {
            _player.Stop();
            _isPlaying = false;
        }

        public void Close()
        {
            _player.Close();
            _isPlaying = false;
        }

        public void Dispose()
        {
            try
            {
                _isPlaying = false;
                _player.Stop();
                _player.Close();
            }
            catch
            {
                // Ignore
            }
        }
    }
}
