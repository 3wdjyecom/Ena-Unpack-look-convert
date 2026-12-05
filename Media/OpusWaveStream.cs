using System;
using System.IO;
using Concentus;
using Concentus.Oggfile;
using NAudio.Wave;

namespace Yoshino_USC
{
    /// <summary>
    /// Streaming Ogg Opus decoder exposed as a NAudio WaveStream.
    /// Packets are decoded on demand, so playback starts immediately and no
    /// whole-track WAV file has to be written first.
    /// </summary>
    internal sealed class OpusWaveStream : WaveStream
    {
        private const int SampleRate = 48000;
        private const int Channels = 2;
        private const int BytesPerSample = sizeof(short);

        private readonly object _sync = new();
        private readonly Stream _input;
        private readonly IOpusDecoder _decoder;
        private readonly OpusOggReadStream _reader;
        private readonly WaveFormat _waveFormat = new(SampleRate, 16, Channels);

        private byte[] _packetPcm = Array.Empty<byte>();
        private int _packetPosition;
        private long _position;
        private bool _disposed;

        public OpusWaveStream(string path)
        {
            _input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                _decoder = OpusCodecFactory.CreateDecoder(SampleRate, Channels);
                _reader = new OpusOggReadStream(_decoder, _input);
            }
            catch
            {
                _input.Dispose();
                throw;
            }
        }

        public override WaveFormat WaveFormat => _waveFormat;

        public override long Length
        {
            get
            {
                double seconds = _reader.TotalTime.TotalSeconds;
                if (seconds <= 0)
                    return 0;
                return (long)(seconds * SampleRate * Channels * BytesPerSample);
            }
        }

        public override long Position
        {
            get
            {
                lock (_sync)
                    return _position;
            }
            set
            {
                lock (_sync)
                    SeekCore(value);
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            lock (_sync)
            {
                int total = 0;
                while (count > 0)
                {
                    if (_packetPosition >= _packetPcm.Length)
                    {
                        if (!DecodeNextPacket())
                            break;
                    }

                    int available = _packetPcm.Length - _packetPosition;
                    int copy = Math.Min(count, available);
                    Buffer.BlockCopy(_packetPcm, _packetPosition, buffer, offset, copy);
                    _packetPosition += copy;
                    offset += copy;
                    count -= copy;
                    total += copy;
                    _position += copy;
                }
                return total;
            }
        }

        private bool DecodeNextPacket()
        {
            short[]? samples;
            try
            {
                samples = _reader.DecodeNextPacket();
            }
            catch
            {
                return false;
            }

            if (samples == null || samples.Length == 0)
                return false;

            _packetPcm = new byte[samples.Length * BytesPerSample];
            Buffer.BlockCopy(samples, 0, _packetPcm, 0, _packetPcm.Length);
            _packetPosition = 0;
            return true;
        }

        private void SeekCore(long target)
        {
            long length = Length;
            if (length > 0 && target > length)
                target = length;
            if (target < 0)
                target = 0;

            TimeSpan time = TimeSpan.FromSeconds(
                target / (double)(SampleRate * Channels * BytesPerSample));
            try
            {
                _reader.SeekTo(time);
            }
            catch
            {
                // Keep the current reader position if the file has no seek table.
                return;
            }

            _packetPcm = Array.Empty<byte>();
            _packetPosition = 0;
            _position = target;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                lock (_sync)
                {
                    _disposed = true;
                    try { _reader.Close(); } catch { }
                    if (_decoder is IDisposable decoder)
                        decoder.Dispose();
                    _input.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }
}
