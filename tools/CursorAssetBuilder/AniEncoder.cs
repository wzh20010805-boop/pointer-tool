using System;
using System.Drawing;
using System.IO;
using System.Text;

namespace CursorAssetBuilder
{
    public static class AniEncoder
    {
        public static void WriteAni(Bitmap[] frames, int hotspotX, int hotspotY, int[] durationsMs, string path)
        {
            File.WriteAllBytes(path, BuildAni(frames, hotspotX, hotspotY, durationsMs));
        }

        public static byte[] BuildAni(Bitmap[] frames, int hotspotX, int hotspotY, int[] durationsMs)
        {
            Validate(frames, hotspotX, hotspotY, durationsMs);
            int[] rates = new int[durationsMs.Length];
            for (int i = 0; i < rates.Length; i++) rates[i] = Math.Max(1, (durationsMs[i] * 60 + 500) / 1000);

            byte[][] cursorFrames = new byte[frames.Length][];
            for (int i = 0; i < frames.Length; i++) cursorFrames[i] = CursorEncoder.BuildCur(frames[i], hotspotX, hotspotY);

            using (MemoryStream body = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(body))
            {
                WriteFourCc(writer, "ACON");
                int defaultRate = rates[0];
                for (int i = 1; i < rates.Length; i++) if (rates[i] < defaultRate) defaultRate = rates[i];
                WriteAnih(writer, frames.Length, frames[0].Width, frames[0].Height, defaultRate);
                WriteRate(writer, rates);
                WriteFrames(writer, cursorFrames);

                byte[] bodyBytes = body.ToArray();
                using (MemoryStream riff = new MemoryStream())
                using (BinaryWriter output = new BinaryWriter(riff))
                {
                    WriteFourCc(output, "RIFF");
                    output.Write(bodyBytes.Length);
                    output.Write(bodyBytes);
                    return riff.ToArray();
                }
            }
        }

        private static void Validate(Bitmap[] frames, int hotspotX, int hotspotY, int[] durationsMs)
        {
            if (frames == null) throw new ArgumentNullException("frames");
            if (durationsMs == null) throw new ArgumentNullException("durationsMs");
            if (frames.Length == 0) throw new ArgumentException("ANI requires at least one frame.", "frames");
            if (durationsMs.Length != frames.Length) throw new ArgumentException("Each ANI frame requires a duration.", "durationsMs");
            if (frames[0] == null) throw new ArgumentException("ANI frames cannot be null.", "frames");
            int width = frames[0].Width;
            int height = frames[0].Height;
            CursorEncoder.ValidateGeometry(width, height, hotspotX, hotspotY);
            for (int i = 0; i < frames.Length; i++)
            {
                if (frames[i] == null || frames[i].Width != width || frames[i].Height != height)
                    throw new ArgumentException("All ANI frames must have identical dimensions.", "frames");
                if (durationsMs[i] <= 0) throw new ArgumentOutOfRangeException("durationsMs");
            }
        }

        private static void WriteAnih(BinaryWriter writer, int frameCount, int width, int height, int defaultRate)
        {
            WriteFourCc(writer, "anih");
            writer.Write(36);
            writer.Write(36);
            writer.Write(frameCount);
            writer.Write(frameCount);
            writer.Write(width);
            writer.Write(height);
            writer.Write(32);
            writer.Write(1);
            writer.Write(defaultRate);
            writer.Write(1);
        }

        private static void WriteRate(BinaryWriter writer, int[] rates)
        {
            WriteFourCc(writer, "rate");
            writer.Write(rates.Length * 4);
            for (int i = 0; i < rates.Length; i++) writer.Write(rates[i]);
        }

        private static void WriteFrames(BinaryWriter writer, byte[][] frames)
        {
            using (MemoryStream payload = new MemoryStream())
            using (BinaryWriter list = new BinaryWriter(payload))
            {
                WriteFourCc(list, "fram");
                for (int i = 0; i < frames.Length; i++) WriteChunk(list, "icon", frames[i]);
                WriteFourCc(writer, "LIST");
                writer.Write((int)payload.Length);
                writer.Write(payload.ToArray());
                if ((payload.Length & 1) != 0) writer.Write((byte)0);
            }
        }

        private static void WriteChunk(BinaryWriter writer, string id, byte[] data)
        {
            WriteFourCc(writer, id);
            writer.Write(data.Length);
            writer.Write(data);
            if ((data.Length & 1) != 0) writer.Write((byte)0);
        }

        private static void WriteFourCc(BinaryWriter writer, string value)
        {
            writer.Write(Encoding.ASCII.GetBytes(value));
        }
    }
}
