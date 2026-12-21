namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    internal sealed partial class Textures
    {
        // Alle Schnitte liegen auf dem Poloshirt-Motiv vor der gemeinsamen
        // Verformung. So bleiben Hände, Haare und Gesicht beim Mischen deckungsgleich.
        private static void PoliceOutfit(int[] pixels, Costume c)
        {
            const int w = 724;
            bool shirt = c.OutfitStyle == 3 && !c.TwoPiece;
            bool bikini = c.Bikini;
            static float Glow(float x) => MathF.Exp(-x*x);
            static int Shade(float r, float g, float b, float factor) =>
                unchecked((int)0xff000000) | Byte(r*factor)<<16 | Byte(g*factor)<<8 | Byte(b*factor);

            for (int y = 201; y < 714; y++)
            for (int x = 91; x < 475; x++)
            {
                int k = y*w+x, px = pixels[k];
                if ((px >>> 24) < 128) continue;
                float r = px>>16 & 255, g = px>>8 & 255, b = px & 255;
                // Hände, Arme, Zopf und vorhandene Hauttöne erhalten.
                if (y < 590 && r > b && (x < 315 && y > 320 || x > 423 && y > 384)
                    && (x > 215 || y > 365 + .86f*(x-140))) continue;
                if (y < 270 && x < 254 && b < r*1.35f) continue;
                if (y < 235 && (x < 238 || x > 341)) continue;
                if (y > 430 && y < 570 && x > 430 && r > b) continue;

                float center = 389 + .19f*(y-330);
                float seam = x-center;
                float depth = y - (bikini ? 376 : 358) + .0048f*seam*seam;
                if (shirt)
                {
                    if (y > 392 || x < 255 || x > 438 || y < 229) continue;
                    float left = 257 + .0045f*Square(y-233);
                    float right = 332 + .86f*(y-230);
                    depth = Math.Max(depth, Math.Max(left-x, x-right));
                    if (depth > 4) continue;
                    if (depth >= 0)
                    {
                        pixels[k] = Shade(17,30,51,1+.7f*Glow(depth-1));
                        continue;
                    }
                }
                else
                {
                    if (y < 235 && r > b) continue;
                    if (y > 630 && (x < 157 + .005f*Square(y-630) || x > 450 - .002f*Square(y-630)))
                    {
                        pixels[k] = 0;
                        continue;
                    }
                    if (y > 632 && (x < 330 && y > 678 + Square((x-225)/12f)
                        || x >= 330 && y > 675 + Square((x-418)/11f)))
                    {
                        pixels[k] = 0;
                        continue;
                    }
                    if (x < 230 && y < 400)
                    {
                        float axis = x + .87f*(y-302);
                        float arm = .51f + .51f*Glow((axis-188)/49f) + .11f*Glow((axis-171)/19f);
                        if (x < 219 + .10f*(y-302))
                        {
                            float fade = Math.Clamp((y - 348 - .86f*(x-140))/17f,0,1);
                            pixels[k] = Shade(207*arm*(1-fade)+fade*r,133*arm*(1-fade)+fade*g,91*arm*(1-fade)+fade*b,1);
                            continue;
                        }
                    }
                    if (x < 222 + .10f*(y-300) && y < 397) depth = -20;
                    float strap = Math.Min(Math.Abs(x-230-.19f*(y-243)),Math.Abs(x-351-.8f*(y-230)));
                    if (seam < 0) depth = y - (bikini ? 376 : 358) + .0021f*seam*seam;
                    float band = 434 + 14*Glow(seam/88f);
                    float waist = (bikini ? 608 : 564) + 32*Glow((x-345)/97f);
                    float hem = 609 + 109*Glow((x-348)/92f);
                    if (y > 535 && y < 588 && x < 304 && r > b*1.25f) continue;
                    if (y > hem && (x < 330 || x > 365))
                    {
                        pixels[k] = Shade(201,135,95,.78f+.28f*Glow((x-(x<330?228:414))/64f));
                        continue;
                    }
                    bool top = depth >= 0 && y <= band;
                    bool bottom = y >= waist;
                    bool straps = y < 357 && strap < (bikini ? 5 : 8);
                    bool corset = !c.TwoPiece && y > band;
                    if (top || bottom || straps || corset)
                    {
                        float light = .38f + .68f*Glow((x-335)/90f) + .32f*Glow((x-446)/32f);
                        float trim = top ? Math.Min(depth,band-y) : bottom ? Math.Min(y-waist,hem-y) : 49;
                        if (top && x < 266) light *= .82f;
                        if (corset) light *= .7f+.36f*Glow((x-358)/47f);
                        light += .3f*Glow((y-374)/20f)*Glow((x-326)/65f) - .18f*Glow((y-421)/12f);
                        if (!bikini)
                        {
                            float lace = MathF.Cos(.35f*x + MathF.Sin(.22f*y)*3)*MathF.Sin(.34f*y) + MathF.Sin(.17f*x+.24f*y);
                            light *= .87f+.12f*lace;
                            if (trim < 11+3*MathF.Sin(x*.45f)) light *= .5f;
                            if (corset && Math.Abs((x-215+(y-448)*.09f)%45) < 3) light *= .4f;
                        }
                        bool gold = bikini && trim < 4 || top && Square(seam/10f)+Square((y-374)/10f)<1;
                        pixels[k] = gold ? Shade(255,199,83,1+.2f*MathF.Sin(y)) :
                            bikini ? Shade(22,79,188,light) : Shade(24,44,92,light);
                        continue;
                    }
                    if (y > band)
                    {
                        float shade = .53f+.52f*Glow((x-353)/102f)+.12f*Glow((x-398)/24f) - .24f*Glow((y-band)/21f)
                            - .32f*Glow((x-373)/6f)*Glow((y-546)/10f);
                        pixels[k] = Shade(214,143,98,shade);
                        continue;
                    }
                }
                float shoulder = .67f+.32f*Glow((x-304)/115f) + .14f*Glow((x-355)/70f);
                float highlight = .17f*Glow((x-338)/42f)*Glow((y-318)/38f);
                float shading = shoulder+highlight-.22f*Glow((x-218)/28f)-.15f*Glow((x-419)/28f)-.38f*Glow(seam/9f)*Glow((y-358)/44f)
                    -.16f*Glow((y-226)/24f)-.13f*Glow(depth/5f);
                if (y < 256 && r > b)
                {
                    float blend = Math.Clamp((y-224)/32f, 0, 1);
                    pixels[k] = Shade(r+(211*shading-r)*blend, g+(139*shading-g)*blend, b+(94*shading-b)*blend, 1);
                }
                else pixels[k] = Shade(211,139,94,shading);
            }
        }
    }
}
