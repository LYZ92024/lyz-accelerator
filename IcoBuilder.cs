using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

// Build a multi-size .ico from a source PNG (or list of PNGs).
internal static class IcoBuilder
{
    private static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("usage: IcoBuilder <src.png> <out.ico>");
            return 2;
        }
        int[] sizes = new int[] { 16, 24, 32, 48, 64, 128, 256 };
        using (Image src = Image.FromFile(args[0]))
        {
            MemoryStream[] pngs = new MemoryStream[sizes.Length];
            for (int i = 0; i < sizes.Length; i++)
            {
                int s = sizes[i];
                using (Bitmap bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.Clear(Color.Transparent);
                        g.DrawImage(src, new Rectangle(0, 0, s, s));
                    }
                    MemoryStream ms = new MemoryStream();
                    bmp.Save(ms, ImageFormat.Png);
                    ms.Position = 0;
                    pngs[i] = ms;
                }
            }

            using (FileStream fs = new FileStream(args[1], FileMode.Create))
            using (BinaryWriter w = new BinaryWriter(fs))
            {
                w.Write((ushort)0);          // reserved
                w.Write((ushort)1);          // type icon
                w.Write((ushort)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    int s = sizes[i];
                    w.Write((byte)(s >= 256 ? 0 : s));
                    w.Write((byte)(s >= 256 ? 0 : s));
                    w.Write((byte)0);
                    w.Write((byte)0);
                    w.Write((ushort)1);
                    w.Write((ushort)32);
                    w.Write((uint)pngs[i].Length);
                    w.Write((uint)offset);
                    offset += (int)pngs[i].Length;
                }
                for (int i = 0; i < sizes.Length; i++)
                {
                    pngs[i].Position = 0;
                    pngs[i].CopyTo(w.BaseStream);
                }
            }
        }
        Console.WriteLine("ok -> " + args[1]);
        return 0;
    }
}
