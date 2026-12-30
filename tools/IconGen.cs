using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace PCoreBinderTools
{
    public static class IconGen
    {
        public static int Main(string[] args)
        {
            try
            {
                string outDir = args.Length > 0 ? args[0] : "assets";
                if (!Directory.Exists(outDir))
                {
                    Directory.CreateDirectory(outDir);
                }

                string logoPath = Path.Combine(outDir, "logo.png");
                string icoPath = Path.Combine(outDir, "app.ico");

                using (Bitmap big = RenderLogo())
                {
                    big.Save(logoPath, ImageFormat.Png);

                    int[] sizes = new int[] { 256, 48, 32, 16 };
                    List<byte[]> pngFrames = new List<byte[]>();
                    pngFrames.Add(File.ReadAllBytes(logoPath));
                    for (int i = 1; i < sizes.Length; i++)
                    {
                        using (Bitmap bmp = new Bitmap(sizes[i], sizes[i], PixelFormat.Format32bppArgb))
                        using (MemoryStream ms = new MemoryStream())
                        {
                            using (Graphics g = Graphics.FromImage(bmp))
                            {
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                                g.CompositingQuality = CompositingQuality.HighQuality;
                                g.DrawImage(big, new Rectangle(0, 0, bmp.Width, bmp.Height),
                                    new Rectangle(0, 0, big.Width, big.Height), GraphicsUnit.Pixel);
                            }
                            bmp.Save(ms, ImageFormat.Png);
                            pngFrames.Add(ms.ToArray());
                        }
                    }
                    WriteMultiSizeIco(icoPath, sizes, pngFrames);
                }
                Console.WriteLine("Generated: " + logoPath);
                Console.WriteLine("Generated: " + icoPath);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("IconGen failed: " + ex.ToString());
                return 1;
            }
        }

        private static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            if (d > rect.Width) d = rect.Width;
            if (d > rect.Height) d = rect.Height;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static Bitmap RenderLogo()
        {
            Bitmap master = new Bitmap(256, 256, PixelFormat.Format32bppArgb);
            try
            {
                DrawLogo(master);
                return master;
            }
            catch
            {
                master.Dispose();
                throw;
            }
        }

        private static void DrawLogo(Bitmap master)
        {
            using (Graphics g = Graphics.FromImage(master))
            {
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.Clear(Color.Transparent);

                // 1. 四周对称金手指引脚（每边 4 枚，电光青渐变，留出舒适边缘空白）
                float[] pinCenters = new float[] { 78f, 111f, 145f, 178f };
                float pinThickness = 13f;
                float pinLen = 26f;
                float pinRadius = 6f;

                using (LinearGradientBrush pinBrushV = new LinearGradientBrush(
                    new PointF(0, 12), new PointF(0, 244),
                    Color.FromArgb(255, 56, 189, 248),
                    Color.FromArgb(255, 2, 132, 199)))
                using (LinearGradientBrush pinBrushH = new LinearGradientBrush(
                    new PointF(12, 0), new PointF(244, 0),
                    Color.FromArgb(255, 56, 189, 248),
                    Color.FromArgb(255, 2, 132, 199)))
                {
                    for (int i = 0; i < pinCenters.Length; i++)
                    {
                        float c = pinCenters[i];
                        using (GraphicsPath pTop = CreateRoundedRect(new RectangleF(c - pinThickness / 2f, 12f, pinThickness, pinLen), pinRadius))
                        {
                            g.FillPath(pinBrushV, pTop);
                        }
                        using (GraphicsPath pBot = CreateRoundedRect(new RectangleF(c - pinThickness / 2f, 256f - 12f - pinLen, pinThickness, pinLen), pinRadius))
                        {
                            g.FillPath(pinBrushV, pBot);
                        }
                        using (GraphicsPath pLeft = CreateRoundedRect(new RectangleF(12f, c - pinThickness / 2f, pinLen, pinThickness), pinRadius))
                        {
                            g.FillPath(pinBrushH, pLeft);
                        }
                        using (GraphicsPath pRight = CreateRoundedRect(new RectangleF(256f - 12f - pinLen, c - pinThickness / 2f, pinLen, pinThickness), pinRadius))
                        {
                            g.FillPath(pinBrushH, pRight);
                        }
                    }
                }

                // 2. 外部柔光底座阴影
                RectangleF bodyRect = new RectangleF(32f, 32f, 192f, 192f);
                using (GraphicsPath shadowPath = CreateRoundedRect(new RectangleF(32f, 37f, 192f, 192f), 44f))
                using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(90, 0, 8, 20)))
                {
                    g.FillPath(shadowBrush, shadowPath);
                }

                // 3. 居中圆角方形芯片晶圆主体（深海石墨蓝渐变）
                using (GraphicsPath bodyPath = CreateRoundedRect(bodyRect, 44f))
                {
                    using (LinearGradientBrush bodyBrush = new LinearGradientBrush(
                        new PointF(28f, 28f), new PointF(228f, 228f),
                        Color.FromArgb(255, 30, 41, 59),
                        Color.FromArgb(255, 15, 23, 42)))
                    {
                        g.FillPath(bodyBrush, bodyPath);
                    }

                    // 裁剪到晶圆内部绘制科技感微光格线与顶部反光
                    g.SetClip(bodyPath);

                    using (LinearGradientBrush sheen = new LinearGradientBrush(
                        new PointF(0f, 28f), new PointF(0f, 128f),
                        Color.FromArgb(36, 125, 211, 252),
                        Color.FromArgb(0, 125, 211, 252)))
                    {
                        g.FillRectangle(sheen, 28f, 28f, 200f, 100f);
                    }

                    using (Pen gridPen = new Pen(Color.FromArgb(22, 148, 163, 184), 1.5f))
                    {
                        float[] lines = new float[] { 68f, 108f, 148f, 188f };
                        for (int i = 0; i < lines.Length; i++)
                        {
                            g.DrawLine(gridPen, 28f, lines[i], 228f, lines[i]);
                            g.DrawLine(gridPen, lines[i], 28f, lines[i], 228f);
                        }
                    }

                    // 右下象限 4 颗暗紫小核阵列点
                    using (SolidBrush eCoreBrush = new SolidBrush(Color.FromArgb(145, 180, 160, 255)))
                    {
                        g.FillEllipse(eCoreBrush, 162f, 162f, 14f, 14f);
                        g.FillEllipse(eCoreBrush, 184f, 162f, 14f, 14f);
                        g.FillEllipse(eCoreBrush, 162f, 184f, 14f, 14f);
                        g.FillEllipse(eCoreBrush, 184f, 184f, 14f, 14f);
                    }

                    g.ResetClip();

                    // 内层微光青蓝描边
                    using (Pen outerGlow = new Pen(Color.FromArgb(70, 76, 194, 255), 7f))
                    {
                        g.DrawPath(outerGlow, bodyPath);
                    }
                    using (Pen rimPen = new Pen(Color.FromArgb(190, 76, 194, 255), 3f))
                    {
                        g.DrawPath(rimPen, bodyPath);
                    }
                }

                // 4. 中心醒目几何粗体 "P" 核心图腾（手动构造矢量轮廓，避免不同系统字体差异）
                using (GraphicsPath pPath = BuildGeometricPPath())
                {
                    using (Pen glowPen = new Pen(Color.FromArgb(65, 56, 189, 248), 14f))
                    {
                        glowPen.LineJoin = LineJoin.Round;
                        g.DrawPath(glowPen, pPath);
                    }
                    using (LinearGradientBrush pBrush = new LinearGradientBrush(
                        new PointF(76f, 68f), new PointF(176f, 192f),
                        Color.FromArgb(255, 125, 211, 252),
                        Color.FromArgb(255, 14, 165, 233)))
                    {
                        g.FillPath(pBrush, pPath);
                    }
                    using (Pen crispPen = new Pen(Color.FromArgb(140, 224, 242, 254), 1.5f))
                    {
                        crispPen.LineJoin = LineJoin.Round;
                        g.DrawPath(crispPen, pPath);
                    }
                }

                // 5. 右上角翡翠绿性能激活状态圆点（带柔和光晕）
                using (SolidBrush greenHalo = new SolidBrush(Color.FromArgb(80, 108, 203, 95)))
                {
                    g.FillEllipse(greenHalo, 174f, 48f, 32f, 32f);
                }
                using (SolidBrush greenDot = new SolidBrush(Color.FromArgb(255, 108, 203, 95)))
                {
                    g.FillEllipse(greenDot, 181f, 55f, 18f, 18f);
                }
                using (SolidBrush whiteHighlight = new SolidBrush(Color.FromArgb(160, 255, 255, 255)))
                {
                    g.FillEllipse(whiteHighlight, 185f, 58f, 6f, 6f);
                }
            }

        }

        private static GraphicsPath BuildGeometricPPath()
        {
            GraphicsPath path = new GraphicsPath();
            path.FillMode = FillMode.Alternate;

            // 外轮廓：无折角平滑现代几何 "P"
            path.AddArc(78f, 74f, 16f, 16f, 180f, 90f);      // 左上圆角
            path.AddLine(86f, 74f, 134f, 74f);                // 顶横边
            path.AddArc(97f, 74f, 74f, 74f, 270f, 180f);      // 右侧大半圆弧
            path.AddLine(134f, 148f, 106f, 148f);             // 横下边
            path.AddLine(106f, 148f, 106f, 180f);             // 竖柱内侧
            path.AddArc(90f, 172f, 16f, 16f, 0f, 90f);        // 竖柱右下圆角
            path.AddLine(98f, 188f, 86f, 188f);               // 竖柱底边
            path.AddArc(78f, 172f, 16f, 16f, 90f, 90f);       // 竖柱左下圆角
            path.CloseFigure();

            // 内部圆润孔洞
            path.StartFigure();
            path.AddLine(106f, 98f, 131f, 98f);
            path.AddArc(118f, 98f, 26f, 26f, 270f, 180f);
            path.AddLine(131f, 124f, 106f, 124f);
            path.CloseFigure();
            return path;
        }

        private static void WriteMultiSizeIco(string icoPath, int[] sizes, List<byte[]> pngFrames)
        {
            using (FileStream fs = new FileStream(icoPath, FileMode.Create, FileAccess.Write))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                // ICONDIR
                bw.Write((ushort)0); // Reserved
                bw.Write((ushort)1); // Type: 1 = ICO
                bw.Write((ushort)sizes.Length);

                int offset = 6 + (16 * sizes.Length);
                for (int i = 0; i < sizes.Length; i++)
                {
                    int sz = sizes[i];
                    byte bSz = (sz >= 256) ? (byte)0 : (byte)sz;
                    bw.Write(bSz);                  // Width
                    bw.Write(bSz);                  // Height
                    bw.Write((byte)0);              // ColorCount
                    bw.Write((byte)0);              // Reserved
                    bw.Write((ushort)1);            // Planes
                    bw.Write((ushort)32);           // BitCount
                    bw.Write((uint)pngFrames[i].Length); // BytesInRes
                    bw.Write((uint)offset);         // ImageOffset
                    offset += pngFrames[i].Length;
                }

                for (int i = 0; i < pngFrames.Count; i++)
                {
                    bw.Write(pngFrames[i]);
                }
            }
        }
    }
}
