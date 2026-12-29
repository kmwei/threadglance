// Build-time only. Create a multi-resolution Windows icon with the same mark as the title bar.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

internal static class Brand
{
    static byte[] Draw(int size)
    {
        using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp))
        using (var bg = new SolidBrush(Color.FromArgb(18,62,54)))
        using (var pen = new Pen(Color.FromArgb(175,248,205), 2.45f))
        using (var shape = new GraphicsPath())
        using (var memory = new MemoryStream())
        {
            g.ScaleTransform(size/32f, size/32f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            shape.AddArc(1,1,16,16,180,90);
            shape.AddArc(15,1,16,16,270,90);
            shape.AddArc(15,15,16,16,0,90);
            shape.AddArc(1,15,16,16,90,90);
            shape.CloseFigure();
            g.FillPath(bg,shape);
            pen.StartCap = pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            g.DrawLines(pen,new[]{new Point(5,17),new Point(10,17),new Point(14,8),
                new Point(18,24),new Point(22,15),new Point(27,15)});
            bmp.Save(memory,ImageFormat.Png);
            return memory.ToArray();
        }
    }

    public static void Main(string[] args)
    {
        int[] sizes = {16, 24, 32, 48, 64, 128, 256};
        byte[][] icons = sizes.Select(Draw).ToArray();
        using (var w = new BinaryWriter(File.Create(args[0])))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + sizes.Length * 16;
            for(int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)sizes[i]); w.Write((byte)sizes[i]);
                w.Write((short)0); w.Write((short)1); w.Write((short)32);
                w.Write(icons[i].Length); w.Write(offset);
                offset += icons[i].Length;
            }
            foreach(var bytes in icons) w.Write(bytes);
        }
    }
}
