using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace Orae
{
    internal static class Artwork
    {
        static byte[] Image(int size)
        {
            using (Bitmap bmp=new Bitmap(size,size,PixelFormat.Format32bppArgb))
            using (Graphics g=Graphics.FromImage(bmp))
            using (GraphicsPath border=new GraphicsPath())
            using (var fill=new LinearGradientBrush(new Rectangle(0,0,128,128),Color.FromArgb(43,86,77),Color.FromArgb(12,40,38),65f))
            using (var line=new Pen(Color.FromArgb(186,251,189),12))
            using (var leaf=new SolidBrush(Color.FromArgb(186,251,189)))
            using (GraphicsPath p=new GraphicsPath())
            using (var memory=new MemoryStream()) {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.ScaleTransform(size/128f,size/128f);
                border.AddArc(3,3,58,58,180,90);
                border.AddArc(67,3,58,58,270,90);
                border.AddArc(67,67,58,58,0,90);
                border.AddArc(3,67,58,58,90,90);
                border.CloseFigure();
                g.FillPath(fill,border);
                line.StartCap=line.EndCap=LineCap.Round;
                g.DrawArc(line,27,30,71,71,-4,277);
                p.AddBezier(57,70,58,44,77,30,107,22);
                p.AddBezier(107,22,100,54,84,68,57,70);
                p.CloseFigure();
                g.FillPath(leaf,p);
                bmp.Save(memory,ImageFormat.Png);
                return memory.ToArray();
            }
        }

        public static void Main(string[] args)
        {
            int[] sizes={16,20,24,32,40,48,64,128,256};
            var images=new List<byte[]>();
            using(var output=new BinaryWriter(File.Create(args[0]))) {
                output.Write((ushort)0); output.Write((ushort)1); output.Write((ushort)sizes.Length);
                int offset=6+16*sizes.Length;
                foreach(int size in sizes) {
                    byte[] data=Image(size);
                    images.Add(data);
                    output.Write((byte)size); output.Write((byte)size); output.Write((ushort)0);
                    output.Write((ushort)1); output.Write((ushort)32); output.Write(data.Length);
                    output.Write(offset); offset+=data.Length;
                }
                foreach(var image in images) output.Write(image);
            }
        }
    }
}

