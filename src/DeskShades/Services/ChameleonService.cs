namespace DeskShades.Services
{
    public static class ChameleonService
    {
        // Breite des Rings um den Shade, aus dem die Umgebungsfarbe gemessen wird (Pixel)
        private const int SampleRingWidth = 12;

        /// <summary>
        /// Ermittelt die durchschnittliche Farbe der Umgebung des Shades und leitet daraus Hintergrund-,
        /// Rahmen- und Textfarben ab. Gemessen wird ein schmaler Ring direkt AUSSERHALB des Fensters
        /// (screenX/Y/width/height in physischen Pixeln) - würde man die Fensterfläche selbst abgreifen,
        /// misst der Shade seine eigene (abgedunkelte) Farbe mit und driftet mit jedem Aufruf Richtung Schwarz.
        /// </summary>
        public static (string backgroundHex, string borderHex, string titleTextHex, string itemTextHex) SampleAdaptiveColors(
            int screenX, int screenY, int width, int height, double opacityPercent = 65)
        {
            long totalR = 0, totalG = 0, totalB = 0;
            int sampleCount = 0;

            try
            {
                int outerW = width + 2 * SampleRingWidth;
                int outerH = height + 2 * SampleRingWidth;

                using var bmp = new Bitmap(outerW, outerH, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(screenX - SampleRingWidth, screenY - SampleRingWidth, 0, 0, new Size(outerW, outerH), CopyPixelOperation.SourceCopy);
                }

                int stepX = Math.Max(1, outerW / 40);
                int stepY = Math.Max(1, outerH / 40);

                for (int y = 0; y < outerH; y += stepY)
                {
                    bool inRingRow = y < SampleRingWidth || y >= outerH - SampleRingWidth;
                    for (int x = 0; x < outerW; x += stepX)
                    {
                        bool inRing = inRingRow || x < SampleRingWidth || x >= outerW - SampleRingWidth;
                        if (!inRing) continue; // Fensterfläche selbst auslassen

                        var c = bmp.GetPixel(x, y);
                        totalR += c.R;
                        totalG += c.G;
                        totalB += c.B;
                        sampleCount++;
                    }
                }
            }
            catch
            {
                // Fallback bei Win32 Graphics Einschränkung
                return ("#99202020", "#55555555", "#E0E0E0", "#F0F0F0");
            }

            if (sampleCount == 0) sampleCount = 1;
            byte avgR = (byte)(totalR / sampleCount);
            byte avgG = (byte)(totalG / sampleCount);
            byte avgB = (byte)(totalB / sampleCount);

            // Tönung / Abdunklung für eleganten Glas-Look
            double luminance = (0.299 * avgR + 0.587 * avgG + 0.114 * avgB) / 255.0;

            byte bgAlpha = (byte)Math.Clamp((opacityPercent / 100.0) * 255.0, 30, 255);

            // Leicht abdunkeln für bessere Lesbarkeit
            byte bgR = (byte)Math.Max(0, (int)(avgR * 0.75));
            byte bgG = (byte)Math.Max(0, (int)(avgG * 0.75));
            byte bgB = (byte)Math.Max(0, (int)(avgB * 0.75));

            string bgHex = $"#{bgAlpha:X2}{bgR:X2}{bgG:X2}{bgB:X2}";

            // Rahmen: Leicht aufgehellter Akzent der gleichen Farbe
            byte borderAlpha = 0x66;
            byte borderR = (byte)Math.Min(255, avgR + 40);
            byte borderG = (byte)Math.Min(255, avgG + 40);
            byte borderB = (byte)Math.Min(255, avgB + 40);
            string borderHex = $"#{borderAlpha:X2}{borderR:X2}{borderG:X2}{borderB:X2}";

            // Textfarben: Hochkontrastierend (Weiß / Hellgrau bei dunklem Hintergrund, Dunkel bei extrem hellem)
            string titleHex = luminance > 0.8 ? "#111111" : "#E8E8E8";
            string itemHex = luminance > 0.8 ? "#222222" : "#F4F4F4";

            return (bgHex, borderHex, titleHex, itemHex);
        }
    }
}
