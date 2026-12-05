using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

internal static class DesignProtectionIcons
{
    private static readonly int[] IconSizes={16,20,24,32,40,48,64,96,128,256};

    private static void Main(string[] args)
    {
        Directory.CreateDirectory(args[0]);
        MakeIcon(Path.Combine(args[0],"ProtectionOn.ico"),true);
        MakeIcon(Path.Combine(args[0],"ProtectionOff.ico"),false);
        MakePreview(args[1]);
    }

    private static Color C(string value) { return ColorTranslator.FromHtml(value); }

    private static Bitmap Draw(int pixels,bool on)
    {
        var bitmap=new Bitmap(pixels,pixels,PixelFormat.Format32bppArgb);
        using(var g=Graphics.FromImage(bitmap))
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            g.ScaleTransform(pixels/64f,pixels/64f);
            var border=on ? C("#5DDE9E") : C("#FF8E93");
            var inner=on ? C("#123E34") : C("#582B38");
            var shade=on ? C("#061E1B") : C("#311620");
            using(var shield=new GraphicsPath())
            {
                shield.StartFigure();
                shield.AddBezier(32,3,26,8,15,12,8,13);
                shield.AddBezier(8,13,7,30,9,47,32,59);
                shield.AddBezier(32,59,55,47,57,30,56,13);
                shield.AddBezier(56,13,49,12,38,8,32,3);
                shield.CloseFigure();
                using(var dark=new Pen(shade,5) { LineJoin=LineJoin.Round })
                using(var edge=new Pen(border,3.8f) { LineJoin=LineJoin.Round })
                using(var fill=new SolidBrush(inner))
                {
                    g.DrawPath(dark,shield);
                    g.FillPath(fill,shield);
                    g.DrawPath(edge,shield);
                }
            }

            // An asymmetric burst keeps the Claude reference recognizable at notification size.
            float[] lengths={14,11,13,11,14,9,13,11,15,10,14};
            var points=new PointF[lengths.Length*2];
            for(int i=0;i<points.Length;i++)
            {
                double angle=-Math.PI*.49+i*Math.PI/lengths.Length;
                double length=i%2==0 ? lengths[i/2] : 4.8;
                points[i]=new PointF(31+(float)(Math.Cos(angle)*length),29+(float)(Math.Sin(angle)*length));
            }
            using(var fill=new SolidBrush(C("#FFE2C4"))) g.FillPolygon(fill,points);
            using(var edge=new SolidBrush(shade)) g.FillEllipse(edge,43,42,19,19);
            using(var fill=new SolidBrush(border)) g.FillEllipse(fill,45,44,15,15);

            using(var ink=new Pen(shade,2.4f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
            {
                if(on) g.DrawLines(ink,new[]{new PointF(49,51.5f),new PointF(51.5f,54),new PointF(56,49.5f)});
                else g.DrawLine(ink,49.5f,51.5f,55.5f,51.5f);
            }
        }
        return bitmap;
    }

    private static byte[] AsDeviceIndependentBitmap(Bitmap image)
    {
        int size=image.Width;
        int maskStride=((size+31)/32)*4;
        using(var bytes=new MemoryStream())
        using(var writer=new BinaryWriter(bytes))
        {
            writer.Write(40);             // BITMAPINFOHEADER
            writer.Write(size);
            writer.Write(size*2);         // XOR image plus the transparency mask
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(0);              // BI_RGB
            writer.Write(size*size*4);
            for(int i=0;i<4;i++) writer.Write(0);
            for(int y=size-1;y>=0;y--)
                for(int x=0;x<size;x++)
                {
                    Color pixel=image.GetPixel(x,y);
                    writer.Write(pixel.B);
                    writer.Write(pixel.G);
                    writer.Write(pixel.R);
                    writer.Write(pixel.A);
                }
            for(int y=size-1;y>=0;y--)
            {
                var row=new byte[maskStride];
                for(int x=0;x<size;x++)
                    if(image.GetPixel(x,y).A==0) row[x/8]|=(byte)(128>>(x%8));
                writer.Write(row);
            }
            return bytes.ToArray();
        }
    }

    private static void MakeIcon(string path,bool on)
    {
        using(var stream=File.Create(path))
        using(var writer=new BinaryWriter(stream))
        {
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)IconSizes.Length);
            var frames=new byte[IconSizes.Length][];
            int offset=6+16*IconSizes.Length;
            for(int i=0;i<IconSizes.Length;i++)
            {
                int size=IconSizes[i];
                using(var bitmap=Draw(size,on)) frames[i]=AsDeviceIndependentBitmap(bitmap);
                writer.Write((byte)(size==256 ? 0 : size));
                writer.Write((byte)(size==256 ? 0 : size));
                writer.Write((byte)0);
                writer.Write((byte)0);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(frames[i].Length);
                writer.Write(offset);
                offset+=frames[i].Length;
            }
            foreach(var frame in frames) writer.Write(frame);
        }
    }

    private static void MakePreview(string path)
    {
        using(var demo=new Bitmap(700,386,PixelFormat.Format32bppArgb))
        using(var g=Graphics.FromImage(demo))
        {
            g.Clear(C("#15151C"));
            using(var background=new SolidBrush(C("#24242E")))
            using(var ink=new SolidBrush(C("#F8F3F4")))
            using(var note=new SolidBrush(C("#BDB7C3")))
            using(var title=new Font("Segoe UI",15,FontStyle.Bold))
            using(var body=new Font("Segoe UI",10))
            {
                for(int i=0;i<2;i++)
                {
                    bool on=i==0;
                    int x=20+i*340;
                    g.FillRectangle(background,x,20,320,344);
                    using(var hero=Draw(174,on)) g.DrawImageUnscaled(hero,x+73,48);
                    g.DrawString(on ? "Protection on" : "Protection off",title,ink,x+24,246);
                    g.DrawString("Notification area sizes",body,note,x+24,292);
                    using(var small=Draw(16,on)) g.DrawImageUnscaled(small,x+25,326);
                    using(var middle=Draw(20,on)) g.DrawImageUnscaled(middle,x+66,324);
                    using(var large=Draw(24,on)) g.DrawImageUnscaled(large,x+108,322);
                }
            }
            demo.Save(path,ImageFormat.Png);
        }
    }
}
