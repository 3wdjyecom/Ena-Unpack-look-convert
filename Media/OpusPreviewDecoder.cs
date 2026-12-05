using System;
using System.IO;
using System.Text;
using Concentus;
using Concentus.Oggfile;

namespace Yoshino_USC
{
    internal static class OpusPreviewDecoder
    {
        private const int SampleRate = 48000;
        private const int Channels = 2;

        public static string PrepareWav(string inputPath, out string temporaryPath)
        {
            temporaryPath = MediaTemp.CreatePath(".wav");
            try
            {
                using var input = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var output = new FileStream(temporaryPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
                using var writer = new BinaryWriter(output, Encoding.ASCII, leaveOpen: true);

                WritePlaceholderHeader(writer);
                long dataBytes = 0;

                IOpusDecoder decoder = OpusCodecFactory.CreateDecoder(SampleRate, Channels);
                var reader = new OpusOggReadStream(decoder, input);

                try
                {
                    while (reader.HasNextPacket)
                    {
                        short[]? samples = reader.DecodeNextPacket();
                        if (samples == null || samples.Length == 0)
                            continue;

                        foreach (short sample in samples)
                            writer.Write(sample);
                        dataBytes += samples.Length * sizeof(short);
                    }
                }
                finally
                {
                    reader.Close();
                    if (decoder is IDisposable disposable)
                        disposable.Dispose();
                }

                if (dataBytes == 0)
                    throw new InvalidDataException("这个 OGG 文件中没有可解码的 Opus 音频。");

                writer.Flush();
                output.Position = 4;
                writer.Write((uint)(36 + dataBytes));
                output.Position = 40;
                writer.Write((uint)dataBytes);
                writer.Flush();

                return temporaryPath;
            }
            catch
            {
                MediaTemp.TryDelete(temporaryPath);
                throw;
            }
        }

        private static void WritePlaceholderHeader(BinaryWriter writer)
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(0u);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16u);
            writer.Write((short)1); // PCM
            writer.Write((short)Channels);
            writer.Write(SampleRate);
            writer.Write(SampleRate * Channels * sizeof(short));
            writer.Write((short)(Channels * sizeof(short)));
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(0u);
        }
    }
}
