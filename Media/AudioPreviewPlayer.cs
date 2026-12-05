using System;
using System.IO;
using NAudio.Wave;

namespace Yoshino_USC
{
    /// <summary>
    /// Reliable audio playback using NAudio. WAV/OGG/Opus playback uses
    /// AudioFileReader, while MP3 uses NAudio's Mp3FileReader decoder.
    /// </summary>
    internal sealed class AudioPreviewPlayer : IDisposable
    {
        private WaveStream? _reader;
        private WaveOutEvent? _output;
        private bool _disposed;

        public event EventHandler? PlaybackStopped;

        public TimeSpan Duration => _reader?.TotalTime ?? TimeSpan.Zero;

        public TimeSpan Position
        {
            get => _reader?.CurrentTime ?? TimeSpan.Zero;
            set
            {
                if (_reader == null)
                    return;
                TimeSpan duration = _reader.TotalTime;
                if (value < TimeSpan.Zero)
                    value = TimeSpan.Zero;
                if (duration > TimeSpan.Zero && value > duration)
                    value = duration;
                _reader.CurrentTime = value;
            }
        }

        public bool IsPlaying => _output?.PlaybackState == PlaybackState.Playing;

        public void Load(string path)
        {
            WaveStream reader = Path.GetExtension(path).Equals(".mp3", StringComparison.OrdinalIgnoreCase)
                ? new Mp3FileReader(path)
                : new AudioFileReader(path);
            Load(reader);
        }

        public void Load(WaveStream reader)
        {
            DisposeOutput();
            _disposed = false;
            _reader = reader;
            _output = new WaveOutEvent { DesiredLatency = 100 };
            _output.Init(_reader);
            _output.PlaybackStopped += OnPlaybackStopped;
            _output.Play();
        }

        public void Play()
        {
            if (_output == null)
                return;
            if (_reader != null && _reader.TotalTime > TimeSpan.Zero &&
                _reader.CurrentTime >= _reader.TotalTime - TimeSpan.FromMilliseconds(250))
                _reader.CurrentTime = TimeSpan.Zero;
            _output.Play();
        }

        public void Pause()
        {
            _output?.Pause();
        }

        public void Stop()
        {
            _output?.Stop();
        }

        private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
        {
            if (!_disposed)
                PlaybackStopped?.Invoke(this, EventArgs.Empty);
        }

        private void DisposeOutput()
        {
            if (_output != null)
            {
                _output.PlaybackStopped -= OnPlaybackStopped;
                try { _output.Stop(); } catch { }
                _output.Dispose();
                _output = null;
            }

            _reader?.Dispose();
            _reader = null;
        }

        public void Dispose()
        {
            _disposed = true;
            DisposeOutput();
        }
    }
}
