// =============================================================================
// Traitement.cs — traduction fidèle du script MATLAB proto.m en C# pur.
// Gris → seuil 250 → imfill → bwareafilt(1) → Canny → Hough → intersections →
// coins HG/HD/BD/BG → homographie (DLT) → focale (Zhang + fminsearch) → pose →
// rectification. Aucune bibliothèque de vision : System.Drawing + maths maison.
// Les boucles lourdes (gris, Canny, Hough, rectification) sont parallélisées ;
// les écritures se font par lignes/colonnes disjointes, sans verrou.
// =============================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Threading.Tasks;

namespace AppCamera
{
    // Résultat complet du traitement (équivalent des sorties MATLAB)
    public class TraitementResult
    {
        public bool Ok;
        public string Erreur;

        public bool[] Binaire;             // BWhole (seuil > 250)
        public bool[] Plein;               // BW (trous remplis, plus grande tache)
        public bool[] Contours;            // E (Canny)
        public List<Segment> Droites;      // toutes les droites Hough
        public List<Segment> Longues4;     // 4 plus longues
        public List<PointF> Intersections; // intersections épurées
        public PointF CoinHG, CoinHD, CoinBD, CoinBG;

        public double[,] H;                // homographie 3x3 normalisée (H33 = 1)
        public double Focale;              // focale estimée (px)
        public double[,] R;                // rotation 3x3 (après correction détrompeur)
        public double[] t;                 // translation 3
        public double Yaw, Pitch, Roll;    // radians

        public bool[] Rectifie;            // vue binaire rectifiée (avant imfill)
        public bool[] RectifiePlein;       // vue rectifiée après imfill
        public double AngleDetrompeur;     // atan2(dx, dy) (rad, NaN si non détecté)
        public bool DetrompeurTrouve;
        public int TailleDetrompeur;       // surface du détrompeur (px, diagnostic)
        public double CorrectionAppliquee; // rotation ajoutée à R autour de r3 (rad)

        public double XpCarre, YpCarre;    // COG du carré sur son plan (0..270)
        public double[] PositionCarre;     // X, Y, Z en mm, repère caméra
        public PointF CentreCarre;         // centroid du carré rectifié
        public PointF CentreDetrompeur;    // centroid du détrompeur rectifié

        public int W, Himg;
    }

    public struct Segment
    {
        public PointF P1, P2;
        public double Longueur;
    }

    public static class TraitementCarre
    {
        public sealed class Echec : Exception
        {
            public Echec(string m) : base(m) { }
        }

        private const double COTE_CARRE_MM = 270.0;
        private const int SEUIL_GRIS = 250;
        private const int MIN_PIXELS_DETROMPEUR = 20;
        private const double ANGLE_REFERENCE_DETROMPEUR = -Math.PI / 2.0;

        // Pose : rotation SO(3), translation, base du plan du carré (r1, r2, r3)
        private sealed class Pose
        {
            public double[,] R;
            public double[] t;
            public double[] r1, r2, r3;
        }

        // Analyse du détrompeur, projetée en vue rectifiée
        private sealed class AnalyseDetrompeur
        {
            public bool Trouve;
            public double Angle;       // atan2(dx, dy), rad
            public double Correction;  // angle de redressement de R autour de r3
            public int Taille;         // px
            public double Cx, Cy;      // centroid du détrompeur en vue rectifiée
        }

        // ==================================================================
        // POINT D'ENTRÉE : équivalent de tout le script proto.m
        // ==================================================================
        public static TraitementResult Traiter(Bitmap bmp)
        {
            var res = new TraitementResult();
            int w = bmp.Width, h = bmp.Height;
            res.W = w;
            res.Himg = h;

            double[] gris = LireNiveauxGris(bmp, w, h);

            bool[] binaire = Binariser(gris, SEUIL_GRIS);
            if (!binaire.Any(b => b))
                throw new Echec("Aucun pixel > 250 : carré non visible ou surexposé.");

            bool[] plein = PlusGrandeComposante(RemplirTrous(binaire, w, h), w, h);
            bool[] contours = Canny(plein, w, h);

            List<Segment> lignes = HoughLignes(contours, w, h, nbPics: 20, seuilRelatif: 0.3, fillGap: 30, minLength: 50);
            if (lignes.Count < 2)
                throw new Echec("Pas assez de droites détectées (Hough).");

            List<Segment> longues = lignes.OrderByDescending(s => s.Longueur).Take(4).ToList();
            List<PointF> intersections = IntersectionsDroites(longues, w, h);
            PointF[] coins = TrierCoins(intersections);

            double[,] H = Homographie(coins);
            double focale = EstimerFocale(H);
            if (double.IsNaN(focale) || focale <= 0)
                throw new Echec("Focale non estimable (contrainte dégénérée).");

            Pose pose = CalculerPose(H, focale, w, h);

            bool[] rectifie, rectifiePlein;
            Rectifier(binaire, plein, H, w, h, out rectifie, out rectifiePlein);

            bool[] imgRect = PlusGrandeComposante(rectifie, w, h);
            double cxCarre, cyCarre;
            if (!Centroid(imgRect, w, h, out cxCarre, out cyCarre))
                throw new Echec("Carré rectifié vide (centroid impossible).");

            double[] posPlan = PositionCarre(H, pose, cxCarre, cyCarre);

            AnalyseDetrompeur det = AnalyserDetrompeur(gris, w, h, binaire, plein, H, imgRect, cxCarre, cyCarre);

            // Redressement de la pose : rotation autour de la normale r3 pour
            // amener le détrompeur dans la direction de référence.
            double[,] Rfinale = det.Trouve
                ? RotationAutourAxe(pose.R, pose.r3, det.Correction)
                : pose.R;

            res.Ok = true;
            res.Binaire = binaire;
            res.Plein = plein;
            res.Contours = contours;
            res.Droites = lignes;
            res.Longues4 = longues;
            res.Intersections = intersections;
            res.CoinHG = coins[0];
            res.CoinHD = coins[1];
            res.CoinBD = coins[2];
            res.CoinBG = coins[3];
            res.H = H;
            res.Focale = focale;
            res.R = Rfinale;
            res.t = pose.t;
            res.Yaw = Math.Atan2(Rfinale[1, 0], Rfinale[0, 0]);
            res.Pitch = Math.Atan2(-Rfinale[2, 0], Math.Sqrt(Rfinale[2, 1] * Rfinale[2, 1] + Rfinale[2, 2] * Rfinale[2, 2]));
            res.Roll = Math.Atan2(Rfinale[2, 1], Rfinale[2, 2]);
            res.Rectifie = rectifie;
            res.RectifiePlein = rectifiePlein;
            res.AngleDetrompeur = det.Trouve ? det.Angle : double.NaN;
            res.DetrompeurTrouve = det.Trouve;
            res.TailleDetrompeur = det.Taille;
            res.CorrectionAppliquee = det.Correction;
            res.CentreCarre = new PointF((float)cxCarre, (float)cyCarre);
            res.CentreDetrompeur = new PointF((float)det.Cx, (float)det.Cy);
            res.XpCarre = posPlan[3];
            res.YpCarre = posPlan[4];
            res.PositionCarre = new[] { posPlan[0], posPlan[1], posPlan[2] };
            return res;
        }

        // ==================================================================
        // ÉTAPES DU PIPELINE (ordre du script MATLAB)
        // ==================================================================

        // Lecture 24 bits → rgb2gray (une ligne par tâche)
        private static double[] LireNiveauxGris(Bitmap bmp, int w, int h)
        {
            var gris = new double[w * h];
            var bmd = bmp.LockBits(new Rectangle(0, 0, w, h),
                ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                unsafe
                {
                    byte* p = (byte*)bmd.Scan0;
                    int stride = bmd.Stride;
                    Parallel.For(0, h, y =>
                    {
                        byte* row = p + y * stride;
                        for (int x = 0; x < w; x++)
                        {
                            byte b = row[3 * x], g = row[3 * x + 1], r = row[3 * x + 2];
                            gris[y * w + x] = 0.299 * r + 0.587 * g + 0.114 * b;
                        }
                    });
                }
            }
            finally { bmp.UnlockBits(bmd); }
            return gris;
        }

        private static bool[] Binariser(double[] gris, int seuil)
        {
            var bw = new bool[gris.Length];
            for (int i = 0; i < gris.Length; i++) bw[i] = gris[i] > seuil;
            return bw;
        }

        // Représentation a x + b y + c = 0 des 4 droites, intersections 2x2 dans
        // l'image, unique(round), puis 4 points les plus éloignés du centre.
        private static List<PointF> IntersectionsDroites(List<Segment> droites, int w, int h)
        {
            var ABC = new List<double[]>();
            foreach (var s in droites)
            {
                double x1 = s.P1.X, y1 = s.P1.Y, x2 = s.P2.X, y2 = s.P2.Y;
                ABC.Add(new[] { y1 - y2, x2 - x1, x1 * y2 - x2 * y1 });
            }

            var pts = new List<PointF>();
            for (int i = 0; i < ABC.Count - 1; i++)
            {
                for (int j = i + 1; j < ABC.Count; j++)
                {
                    double det = ABC[i][0] * ABC[j][1] - ABC[i][1] * ABC[j][0];
                    if (Math.Abs(det) < 1e-6) continue;
                    double ux = (-ABC[i][2] * ABC[j][1] + ABC[i][1] * ABC[j][2]) / det;
                    double uy = (-ABC[i][0] * ABC[j][2] + ABC[i][2] * ABC[j][0]) / det;
                    if (ux >= 1 && ux <= w && uy >= 1 && uy <= h)
                        pts.Add(new PointF((float)Math.Round(ux), (float)Math.Round(uy)));
                }
            }
            // pts = unique(round(pts),'rows')
            pts = pts.GroupBy(p => new { X = (int)p.X, Y = (int)p.Y })
                     .Select(g => g.First()).ToList();

            if (pts.Count < 4)
                throw new Echec("Moins de 4 intersections détectées.");

            if (pts.Count > 4)
            {
                float cx = pts.Average(p => p.X), cy = pts.Average(p => p.Y);
                pts = pts.OrderByDescending(p => (p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy))
                         .Take(4).ToList();
            }
            return pts;
        }

        // s = x+y (min = HG, max = BD), d = x-y (min = BG, max = HD)
        private static PointF[] TrierCoins(List<PointF> pts)
        {
            int iHG = 0, iHD = 0, iBD = 0, iBG = 0;
            double sMin = double.MaxValue, sMax = -double.MaxValue;
            double dMin = double.MaxValue, dMax = -double.MaxValue;
            for (int k = 0; k < pts.Count; k++)
            {
                double s = pts[k].X + pts[k].Y;
                double d = pts[k].X - pts[k].Y;
                if (s < sMin) { sMin = s; iHG = k; }
                if (s > sMax) { sMax = s; iBD = k; }
                if (d < dMin) { dMin = d; iBG = k; }
                if (d > dMax) { dMax = d; iHD = k; }
            }
            return new[] { pts[iHG], pts[iHD], pts[iBD], pts[iBG] };
        }

        // Homographie DLT : carré réel 0..270, A 8x9, vecteur propre min de A'*A
        // (= V(:,end) de [U,S,V]=svd(A)), H = reshape(h,3,3)' / H(3,3).
        private static double[,] Homographie(PointF[] coins)
        {
            double[,] P_r =
            {
                {   0,   0 },
                { 270,   0 },
                { 270, 270 },
                {   0, 270 }
            };

            var A = new double[8, 9];
            for (int i = 0; i < 4; i++)
            {
                double X = P_r[i, 0], Y = P_r[i, 1];
                double u = coins[i].X, v = coins[i].Y;
                int l = 2 * i;
                A[l, 0] = -X; A[l, 1] = -Y; A[l, 2] = -1; A[l, 6] = X * u; A[l, 7] = Y * u; A[l, 8] = u;
                A[l + 1, 3] = -X; A[l + 1, 4] = -Y; A[l + 1, 5] = -1; A[l + 1, 6] = X * v; A[l + 1, 7] = Y * v; A[l + 1, 8] = v;
            }

            double[] hv = VecteurPropreMin(MulAAc(A), 9);

            var H = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    H[i, j] = hv[3 * i + j];
            double h33 = H[2, 2];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    H[i, j] /= h33;
            return H;
        }

        // Focale par la contrainte de Zhang : e = (h1' * B * h2)^2 avec
        // B = inv(K)' * inv(K) = diag(1/f^2, 1/f^2, 1) ; fminsearch depuis f0=1000.
        private static double EstimerFocale(double[,] H)
        {
            double[] h1 = { H[0, 0], H[1, 0], H[2, 0] };
            double[] h2 = { H[0, 1], H[1, 1], H[2, 1] };

            Func<double, double> errFun = f =>
            {
                double hf = (h1[0] * h2[0] + h1[1] * h2[1]) / (f * f) + h1[2] * h2[2];
                return hf * hf;
            };
            return Fminsearch(errFun, 1000);
        }

        // Pose : Bpose = inv(K) * H ; lambda = 2/(|b1|+|b2|) ; projection SO(3)
        // (Gram-Schmidt de r2 sur r1 puis r3 = r1 x r2, équivalent de U*V' pour
        // une rotation quasi pure).
        private static Pose CalculerPose(double[,] H, double focale, int w, int h)
        {
            int cxp = w / 2, cyp = h / 2;

            double[,] Kinv =
            {
                { 1.0 / focale, 0, -cxp / focale },
                { 0, 1.0 / focale, -cyp / focale },
                { 0, 0, 1 }
            };
            double[,] Bpose = Mul(Kinv, H);
            double[] b1 = Col(Bpose, 0), b2 = Col(Bpose, 1), b3 = Col(Bpose, 2);

            double normB1 = Norme(b1), normB2 = Norme(b2);
            if (normB1 < 1e-12 || normB2 < 1e-12)
                throw new Echec("Pose non calculable (homographie dégénérée).");
            double lambda = 2 / (normB1 + normB2);

            double[] r1 = Normalize(Scale(b1, lambda));
            double[] b2c = Add(Scale(b2, lambda), Scale(r1, -Dot(Scale(b2, lambda), r1)));
            double[] r2 = Normalize(b2c);
            double[] r3 = Cross(r1, r2);

            return new Pose
            {
                R = new double[,] { { r1[0], r2[0], r3[0] },
                                    { r1[1], r2[1], r3[1] },
                                    { r1[2], r2[2], r3[2] } },
                t = Scale(b3, lambda),
                r1 = r1, r2 = r2, r3 = r3
            };
        }

        // imwarp(B, projective2d(inv(H)')) : échantillonnage inverse x_in = H'*(u,v,1)
        private static void Rectifier(bool[] binaire, bool[] plein, double[,] H,
                                      int w, int h, out bool[] rectifieOut, out bool[] rectifiePleinOut)
        {
            // Locaux obligatoires : un paramètre out ne peut pas être capturé
            // dans la lambda du Parallel.For (CS1628).
            var rectifie = new bool[w * h];
            var rectifiePlein = new bool[w * h];
            double[,] TinvMat = Transpose(H);   // = H'

            Parallel.For(0, h, v =>
            {
                for (int u = 0; u < w; u++)
                {
                    double x = TinvMat[0, 0] * u + TinvMat[0, 1] * v + TinvMat[0, 2];
                    double y = TinvMat[1, 0] * u + TinvMat[1, 1] * v + TinvMat[1, 2];
                    double z = TinvMat[2, 0] * u + TinvMat[2, 1] * v + TinvMat[2, 2];
                    if (Math.Abs(z) < 1e-12) continue;
                    x /= z; y /= z;
                    int xi = (int)Math.Round(x), yi = (int)Math.Round(y);
                    if (xi >= 0 && xi < w && yi >= 0 && yi < h)
                    {
                        rectifie[v * w + u] = binaire[yi * w + xi];
                        rectifiePlein[v * w + u] = plein[yi * w + xi];
                    }
                }
            });
            rectifieOut = rectifie;
            rectifiePleinOut = rectifiePlein;
        }

        // COG du carré (px) → plan du carré via inv(H) → repère caméra via la
        // pose (r1, r2, t), passage en mm. Renvoie [X, Y, Z, Xp, Yp].
        private static double[] PositionCarre(double[,] H, Pose pose, double cxCarre, double cyCarre)
        {
            double[,] Hinv = Inverse3x3Double(H);
            double su = Hinv[0, 0] * cxCarre + Hinv[0, 1] * cyCarre + Hinv[0, 2];
            double sv = Hinv[1, 0] * cxCarre + Hinv[1, 1] * cyCarre + Hinv[1, 2];
            double sw = Hinv[2, 0] * cxCarre + Hinv[2, 1] * cyCarre + Hinv[2, 2];
            if (Math.Abs(sw) < 1e-12) throw new Echec("inv(H) : COG non projetable.");
            double Xp = su / sw, Yp = sv / sw;

            double[] Pcam =
            {
                pose.r1[0] * Xp + pose.r2[0] * Yp + pose.t[0],
                pose.r1[1] * Xp + pose.r2[1] * Yp + pose.t[1],
                pose.r1[2] * Xp + pose.r2[2] * Yp + pose.t[2]
            };
            double[] mm = Scale(Pcam, COTE_CARRE_MM);
            return new[] { mm[0], mm[1], mm[2], Xp, Yp };
        }

        // ==================================================================
        // DÉTROMPEUR
        // ==================================================================

        // Le détrompeur = pixels remplis par imfill (BW && !masque) dans
        // l'image ORIGINALE, centroid projeté en vue rectifiée par T = inv(H)'.
        // Fallback : plus grand trou de la vue rectifiée si rien n'est trouvé.
        private static AnalyseDetrompeur AnalyserDetrompeur(double[] gris, int w, int h,
            bool[] binaire, bool[] plein, double[,] H, bool[] imgRect,
            double cxCarre, double cyCarre)
        {
            var det = new AnalyseDetrompeur { Cx = cxCarre, Cy = cyCarre };

            bool[] detrompeurImg = DifferenceDetrompeur(gris, w, h, plein, binaire);
            if (detrompeurImg != null)
                detrompeurImg = PlusGrandeComposante(detrompeurImg, w, h);

            bool detOk = false;
            double cxHole = cxCarre, cyHole = cyCarre;

            if (detrompeurImg != null && Centroid(detrompeurImg, w, h, out cxHole, out cyHole))
            {
                det.Taille = CompterPixels(detrompeurImg);

                // Projection centroid trou -> vue rectifiée : q = T * p, T = inv(H)'
                double[,] Tmat = Transpose(Inverse3x3Double(H));
                double qx = Tmat[0, 0] * cxHole + Tmat[0, 1] * cyHole + Tmat[0, 2];
                double qy = Tmat[1, 0] * cxHole + Tmat[1, 1] * cyHole + Tmat[1, 2];
                double qw = Tmat[2, 0] * cxHole + Tmat[2, 1] * cyHole + Tmat[2, 2];
                if (Math.Abs(qw) > 1e-12)
                {
                    det.Cx = qx / qw;
                    det.Cy = qy / qw;
                    detOk = true;
                }
            }

            if (!detOk)
            {
                bool[] fallback = TrouPlusGrand(imgRect, w, h);
                if (Centroid(fallback, w, h, out det.Cx, out det.Cy))
                {
                    det.Taille = CompterPixels(fallback);
                    detOk = true;
                }
            }

            if (!detOk)
                return det;

            det.Trouve = true;
            det.Angle = Math.Atan2(cxCarre - det.Cx, cyCarre - det.Cy);  // atan2(dx,dy)
            det.Correction = ANGLE_REFERENCE_DETROMPEUR - det.Angle;
            return det;
        }

        // Différence imfill (BW && !masque) dans l'image originale. Candidats :
        // seuil 250 fidèle MATLAB, puis 252/254 avec fermeture morphologique 3x3
        // avant imfill ; on garde le plus grand trou rempli (monter le seuil
        // restitue les pixels du trou enlevés par la réflexion). Garde-fou :
        // détrompeur ≥ MIN_PIXELS_DETROMPEUR et ≤ 50 % de la surface du carré.
        private static bool[] DifferenceDetrompeur(double[] gris, int w, int h,
                                                   bool[] BW, bool[] BWhole)
        {
            int aireMax = CompterPixels(BW) / 2;

            bool[] meilleur = null;
            int tailleMeilleure = 0;

            var essais = new (int seuil, bool fermeture)[]
            {
                (SEUIL_GRIS, false),        // chaîne principale (fidèle MATLAB)
                (SEUIL_GRIS, true),         // fermeture morphologique
                (SEUIL_GRIS + 2, true),     // seuil 252 + fermeture
                (SEUIL_GRIS + 4, true)      // seuil 254 + fermeture
            };

            foreach (var essai in essais)
            {
                bool chainePrincipale = essai.seuil == SEUIL_GRIS && !essai.fermeture;

                bool[] masque, plein;
                if (chainePrincipale)
                {
                    masque = BWhole;        // déjà calculé au seuil 250
                    plein = BW;             // BW = imfill(BWhole), plus grande comp.
                }
                else
                {
                    masque = new bool[w * h];
                    for (int i = 0; i < gris.Length; i++) masque[i] = gris[i] > essai.seuil;
                    if (essai.fermeture) masque = FermetureMorpho(masque, w, h);
                    plein = RemplirTrous(masque, w, h);
                }

                var diff = new bool[w * h];
                for (int i = 0; i < diff.Length; i++) diff[i] = plein[i] && !masque[i];
                diff = PlusGrandeComposante(diff, w, h);
                int n = CompterPixels(diff);

                if (n >= MIN_PIXELS_DETROMPEUR && n <= aireMax && n > tailleMeilleure)
                {
                    tailleMeilleure = n;
                    meilleur = diff;
                }
            }
            return meilleur;
        }

        // Fermeture morphologique 3x3 (dilatation puis érosion, 8-connexe) :
        // rebouche les manques du masque blanc pour que imfill referme le trou.
        private static bool[] FermetureMorpho(bool[] bw, int w, int h)
        {
            var dil = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool v = false;
                    for (int dy = -1; dy <= 1 && !v; dy++)
                        for (int dx = -1; dx <= 1 && !v; dx++)
                        {
                            int xx = Clamp(x + dx, 0, w - 1), yy = Clamp(y + dy, 0, h - 1);
                            if (bw[yy * w + xx]) v = true;
                        }
                    dil[y * w + x] = v;
                }

            var ero = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool v = true;
                    for (int dy = -1; dy <= 1 && v; dy++)
                        for (int dx = -1; dx <= 1 && v; dx++)
                        {
                            int xx = Clamp(x + dx, 0, w - 1), yy = Clamp(y + dy, 0, h - 1);
                            if (!dil[yy * w + xx]) v = false;
                        }
                    ero[y * w + x] = v;
                }
            return ero;
        }

        // ==================================================================
        // PRIMITIVES BINAIRES (imfill, bwareafilt, regionprops, bwarea)
        // ==================================================================

        // imfill(bw, 'holes') : BFS 4-connexe depuis la bordure sur le fond ;
        // le fond non atteint = trou → devient objet.
        private static bool[] RemplirTrous(bool[] bw, int w, int h)
        {
            var hors = new bool[w * h];
            var q = new Queue<int>();
            Func<int, bool> fond = i => !bw[i];

            for (int x = 0; x < w; x++)
            {
                if (fond(x)) { hors[x] = true; q.Enqueue(x); }
                int b = (h - 1) * w + x;
                if (fond(b)) { hors[b] = true; q.Enqueue(b); }
            }
            for (int y = 0; y < h; y++)
            {
                int l = y * w, r = y * w + w - 1;
                if (fond(l)) { hors[l] = true; q.Enqueue(l); }
                if (fond(r)) { hors[r] = true; q.Enqueue(r); }
            }

            while (q.Count > 0)
            {
                int i = q.Dequeue();
                int x = i % w, y = i / w;
                Action<int> essai = j =>
                {
                    if (j >= 0 && j < w * h && fond(j) && !hors[j]) { hors[j] = true; q.Enqueue(j); }
                };
                if (x > 0) essai(i - 1);
                if (x < w - 1) essai(i + 1);
                if (y > 0) essai(i - w);
                if (y < h - 1) essai(i + w);
            }

            var res = (bool[])bw.Clone();
            for (int i = 0; i < bw.Length; i++)
                if (!bw[i] && !hors[i]) res[i] = true;
            return res;
        }

        // bwareafilt(BW,1) : plus grande composante connexe (4-connexe)
        private static bool[] PlusGrandeComposante(bool[] bw, int w, int h)
        {
            var keep = new bool[w * h];
            var vu = new bool[w * h];
            int meilleur = 0;
            var meilleurIdx = new List<int>();

            for (int i = 0; i < bw.Length; i++)
            {
                if (!bw[i] || vu[i]) continue;
                var groupe = new List<int> { i };
                vu[i] = true;
                for (int k = 0; k < groupe.Count; k++)
                {
                    int j = groupe[k];
                    int x = j % w, y = j / w;
                    Action<int> essai = m =>
                    {
                        if (m >= 0 && m < bw.Length && bw[m] && !vu[m]) { vu[m] = true; groupe.Add(m); }
                    };
                    if (x > 0) essai(j - 1);
                    if (x < w - 1) essai(j + 1);
                    if (y > 0) essai(j - w);
                    if (y < h - 1) essai(j + w);
                }
                if (groupe.Count > meilleur) { meilleur = groupe.Count; meilleurIdx = groupe; }
            }

            foreach (int i in meilleurIdx) keep[i] = true;
            return keep;
        }

        private static int CompterPixels(bool[] bw)
        {
            int n = 0;
            foreach (bool b in bw) if (b) n++;
            return n;
        }

        private static bool Centroid(bool[] bw, int w, int h, out double cx, out double cy)
        {
            long sx = 0, sy = 0, n = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (bw[y * w + x]) { sx += x; sy += y; n++; }
            if (n == 0) { cx = cy = 0; return false; }
            cx = (double)sx / n;
            cy = (double)sy / n;
            return true;
        }

        // Plus grand TROU d'une image binaire : plus grande composante du
        // complément non connectée à la bordure (le trou, pas le fond externe).
        // Équivalent de bwareafilt(imcomplement(img),1) restreint à l'intérieur.
        private static bool[] TrouPlusGrand(bool[] img, int w, int h)
        {
            var fondExterne = new bool[w * h];
            var vu = new bool[w * h];
            var q = new Queue<int>();

            for (int x = 0; x < w; x++)
            {
                if (!img[x]) { fondExterne[x] = true; vu[x] = true; q.Enqueue(x); }
                int b = (h - 1) * w + x;
                if (!img[b]) { fondExterne[b] = true; vu[b] = true; q.Enqueue(b); }
            }
            for (int y = 0; y < h; y++)
            {
                int l = y * w, r = y * w + w - 1;
                if (!img[l]) { fondExterne[l] = true; vu[l] = true; q.Enqueue(l); }
                if (!img[r]) { fondExterne[r] = true; vu[r] = true; q.Enqueue(r); }
            }
            while (q.Count > 0)
            {
                int i = q.Dequeue();
                int x = i % w, y = i / w;
                Action<int> essai = j =>
                {
                    if (j >= 0 && j < w * h && !img[j] && !vu[j]) { vu[j] = true; q.Enqueue(j); }
                };
                if (x > 0) essai(i - 1);
                if (x < w - 1) essai(i + 1);
                if (y > 0) essai(i - w);
                if (y < h - 1) essai(i + w);
            }

            var meilleur = new bool[w * h];
            int tailleMeilleure = 0;
            for (int i = 0; i < w * h; i++)
            {
                if (img[i] || vu[i]) continue;
                var groupe = new List<int> { i };
                vu[i] = true;
                for (int k = 0; k < groupe.Count; k++)
                {
                    int j = groupe[k];
                    int x = j % w, y = j / w;
                    Action<int> essai = m =>
                    {
                        if (m >= 0 && m < w * h && !img[m] && !vu[m]) { vu[m] = true; groupe.Add(m); }
                    };
                    if (x > 0) essai(j - 1);
                    if (x < w - 1) essai(j + 1);
                    if (y > 0) essai(j - w);
                    if (y < h - 1) essai(j + w);
                }
                if (groupe.Count > tailleMeilleure)
                {
                    tailleMeilleure = groupe.Count;
                    Array.Clear(meilleur, 0, meilleur.Length);
                    foreach (int m in groupe) meilleur[m] = true;
                }
            }
            return meilleur;
        }

        // ==================================================================
        // CONTOURS (edge Canny) — boucles parallélisées par lignes
        // ==================================================================

        private static bool[] Canny(bool[] bw, int w, int h)
        {
            double[] img = new double[w * h];
            for (int i = 0; i < bw.Length; i++) img[i] = bw[i] ? 1.0 : 0.0;

            double[] lis = LisserGaussien(img, w, h);
            double[] mag, dir;
            GradientSobel(lis, w, h, out mag, out dir);

            // Seuils dans l'esprit de MATLAB sur image logique : 70 % / 40 % du
            // spectre des magnitudes non nulles.
            var mags = mag.Where(m => m > 0).OrderBy(m => m).ToList();
            double high = mags.Count > 0 ? mags[(int)Math.Floor(0.7 * (mags.Count - 1))] : 0;
            double low = high * 0.4;

            double[] nms = SuppressionNonMaxima(mag, dir, w, h);
            return Hysteresis(nms, high, low, w, h);
        }

        // Lissage gaussien 5x5 (sigma ≈ 1.4), pré-traitement de edge/canny
        private static double[] LisserGaussien(double[] img, int w, int h)
        {
            double[,] g5 =
            {
                {2, 4,  5,  4,  2},
                {4, 9, 12,  9,  4},
                {5,12, 15, 12,  5},
                {4, 9, 12,  9,  4},
                {2, 4,  5,  4,  2}
            };
            var lis = new double[w * h];
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    double s = 0, p = 0;
                    for (int ky = -2; ky <= 2; ky++)
                        for (int kx = -2; kx <= 2; kx++)
                        {
                            int xx = Clamp(x + kx, 0, w - 1), yy = Clamp(y + ky, 0, h - 1);
                            s += g5[ky + 2, kx + 2] * img[yy * w + xx];
                            p += g5[ky + 2, kx + 2];
                        }
                    lis[y * w + x] = s / p;
                }
            });
            return lis;
        }

        private static double MagAt(double[] m, int ww, int hh, int xx, int yy)
        {
            if (xx < 1 || xx >= ww - 1 || yy < 1 || yy >= hh - 1) return 0;
            return m[yy * ww + xx];
        }

        private static void GradientSobel(double[] lis, int w, int h, out double[] magOut, out double[] dirOut)
        {
            // Locaux obligatoires : un paramètre out ne peut pas être capturé
            // dans la lambda du Parallel.For (CS1628).
            var mag = new double[w * h];
            var dir = new double[w * h];
            Parallel.For(1, h - 1, y =>
            {
                for (int x = 1; x < w - 1; x++)
                {
                    double a = lis[(y - 1) * w + x - 1], b = lis[(y - 1) * w + x], c = lis[(y - 1) * w + x + 1];
                    double d = lis[y * w + x - 1], e = lis[y * w + x + 1];
                    double f = lis[(y + 1) * w + x - 1], g = lis[(y + 1) * w + x], hh = lis[(y + 1) * w + x + 1];
                    double gx = -a + c - 2 * d + 2 * e - f + g;
                    double gy = -a - 2 * b - c + f + 2 * g + hh;
                    mag[y * w + x] = Math.Sqrt(gx * gx + gy * gy);
                    dir[y * w + x] = Math.Atan2(gy, gx);
                }
            });
            magOut = mag;
            dirOut = dir;
        }

        private static double[] SuppressionNonMaxima(double[] mag, double[] dir, int w, int h)
        {
            var nms = new double[w * h];
            Parallel.For(1, h - 1, y =>
            {
                for (int x = 1; x < w - 1; x++)
                {
                    if (mag[y * w + x] <= 0) continue;
                    double deg = dir[y * w + x] * 180.0 / Math.PI;
                    if (deg < 0) deg += 180;
                    int dx1 = 0, dy1 = 0;
                    if (deg < 22.5 || deg >= 157.5) { dx1 = 1; dy1 = 0; }
                    else if (deg < 67.5) { dx1 = 1; dy1 = 1; }
                    else if (deg < 112.5) { dx1 = 0; dy1 = 1; }
                    else { dx1 = 1; dy1 = -1; }
                    double m = mag[y * w + x];
                    if (m >= MagAt(mag, w, h, x + dx1, y + dy1) &&
                        m >= MagAt(mag, w, h, x - dx1, y - dy1))
                        nms[y * w + x] = m;
                }
            });
            return nms;
        }

        // Hystérésis : BFS depuis les contours forts vers les faibles
        private static bool[] Hysteresis(double[] nms, double high, double low, int w, int h)
        {
            var edge = new bool[w * h];
            var q = new Queue<int>();
            for (int i = 0; i < nms.Length; i++)
                if (nms[i] >= high) { edge[i] = true; q.Enqueue(i); }
            while (q.Count > 0)
            {
                int i = q.Dequeue();
                int x = i % w, y = i / w;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dxx = -1; dxx <= 1; dxx++)
                    {
                        int nx = x + dxx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int j = ny * w + nx;
                        if (!edge[j] && nms[j] >= low) { edge[j] = true; q.Enqueue(j); }
                    }
            }
            return edge;
        }

        // ==================================================================
        // HOUGH (hough + houghpeaks + houghlines)
        // ==================================================================

        private static List<Segment> HoughLignes(bool[] edge, int w, int h,
            int nbPics, double seuilRelatif, int fillGap, int minLength)
        {
            double diag = Math.Sqrt(w * w + h * h);
            int nbTheta = 180;                                    // theta = 0°..179°, pas 1°
            int nbRho = (int)Math.Ceiling(2 * diag) + 1;          // rho ∈ [-diag, diag], pas 1
            var Hacc = new int[nbRho, nbTheta];

            double[] cosT = new double[nbTheta], sinT = new double[nbTheta];
            for (int t = 0; t < nbTheta; t++)
            {
                double th = t * Math.PI / 180.0;
                cosT[t] = Math.Cos(th);
                sinT[t] = Math.Sin(th);
            }

            var px = new List<int>();
            var py = new List<int>();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (edge[y * w + x]) { px.Add(x); py.Add(y); }

            if (px.Count == 0) throw new Echec("Aucun pixel de contour (Canny).");

            // Accumulateur : une tâche par colonne theta (écritures disjointes)
            int diagInt = (int)diag;
            Parallel.For(0, nbTheta, t =>
            {
                double c = cosT[t], s = sinT[t];
                for (int k = 0; k < px.Count; k++)
                {
                    int ri = (int)Math.Round(px[k] * c + py[k] * s) + diagInt;
                    if (ri >= 0 && ri < nbRho) Hacc[ri, t]++;
                }
            });

            double seuil = seuilRelatif * Max2D(Hacc);

            // houghpeaks : maxima locaux > seuil, suppression de voisinage 5x5
            var pics = new List<Tuple<int, int>>();
            var masque = new HashSet<int>();
            for (int p = 0; p < nbPics; p++)
            {
                int bestR = -1, bestT = -1, bestV = 0;
                for (int r = 1; r < nbRho - 1; r++)
                    for (int t = 1; t < nbTheta - 1; t++)
                    {
                        if (masque.Contains(r * nbTheta + t)) continue;
                        int v = Hacc[r, t];
                        if (v < seuil || v == 0) continue;
                        bool ok = true;
                        for (int dr = -1; dr <= 1 && ok; dr++)
                            for (int dt = -1; dt <= 1; dt++)
                            {
                                if (dr == 0 && dt == 0) continue;
                                if (Hacc[Clamp(r + dr, 0, nbRho - 1), Clamp(t + dt, 0, nbTheta - 1)] > v)
                                { ok = false; break; }
                            }
                        if (ok && v > bestV) { bestV = v; bestR = r; bestT = t; }
                    }
                if (bestR < 0) break;
                pics.Add(Tuple.Create(bestR, bestT));
                for (int dr = -2; dr <= 2; dr++)
                    for (int dt = -2; dt <= 2; dt++)
                    {
                        int rr = Clamp(bestR + dr, 0, nbRho - 1), tt = Clamp(bestT + dt, 0, nbTheta - 1);
                        masque.Add(rr * nbTheta + tt);
                    }
            }

            if (pics.Count == 0) throw new Echec("Aucun pic dans l'accumulateur de Hough.");

            // houghlines : pixels proches de la droite (tolérance 1 px), segments
            var lignes = new List<Segment>();
            foreach (var pic in pics)
            {
                double rho = pic.Item1 - diag;
                double theta = pic.Item2 * Math.PI / 180.0;
                double c = Math.Cos(theta), s = Math.Sin(theta);

                var lp = new List<Tuple<int, int>>();
                for (int k = 0; k < px.Count; k++)
                {
                    double rhoPix = px[k] * c + py[k] * s;
                    if (Math.Abs(rhoPix - rho) <= 0.5)
                        lp.Add(Tuple.Create(px[k], py[k]));
                }
                if (lp.Count < 2) continue;

                // Direction locale : perpendiculaire au normal (c, s), croissante en y
                double dx = -s, dy = c;
                if (dy < 0 || (Math.Abs(dy) < 1e-12 && dx < 0)) { dx = -dx; dy = -dy; }

                Func<Tuple<int, int>, double> coord = p => p.Item1 * dx + p.Item2 * dy;
                lp.Sort((a, b) => coord(a).CompareTo(coord(b)));

                // Découpage selon FillGap (30 px) le long de la droite
                double? last = null;
                var seg = new List<Tuple<int, int>>();
                var segments = new List<List<Tuple<int, int>>>();
                foreach (var p in lp)
                {
                    double cc = coord(p);
                    if (last.HasValue && cc - last.Value > fillGap)
                    {
                        segments.Add(seg);
                        seg = new List<Tuple<int, int>>();
                    }
                    seg.Add(p);
                    last = cc;
                }
                segments.Add(seg);

                foreach (var sg in segments)
                {
                    var p1 = sg.First();
                    var p2 = sg.Last();
                    double L = Math.Sqrt(Math.Pow(p2.Item1 - p1.Item1, 2) + Math.Pow(p2.Item2 - p1.Item2, 2));
                    if (L >= minLength)
                        lignes.Add(new Segment { P1 = new PointF(p1.Item1, p1.Item2), P2 = new PointF(p2.Item1, p2.Item2), Longueur = L });
                }
            }
            return lignes;
        }

        private static int Max2D(int[,] v)
        {
            int m = 0;
            foreach (var x in v) if (x > m) m = x;
            return m;
        }

        // ==================================================================
        // MATHS
        // ==================================================================

        // fminsearch unidimensionnel (Nelder-Mead simplifié, f0 = 1000)
        private static double Fminsearch(Func<double, double> f, double x0)
        {
            double x1 = x0, x2 = x0 + Math.Max(0.05, Math.Abs(x0) * 0.05);
            double fx1 = f(x1), fx2 = f(x2);
            for (int it = 0; it < 200; it++)
            {
                if (fx1 > fx2) { (x1, x2) = (x2, x1); (fx1, fx2) = (fx2, fx1); }
                double xR = x1 + 2 * (x1 - x2); double fxR = f(xR);
                if (fxR < fx1)
                {
                    double xE = x1 + 3 * (x1 - x2); double fxE = f(xE);
                    if (fxE < fxR) { x2 = xE; fx2 = fxE; }
                    else { x2 = xR; fx2 = fxR; }
                }
                else
                {
                    double xC = x1 + 0.5 * (x2 - x1); double fxC = f(xC);
                    if (fxC < fx2) { x2 = xC; fx2 = fxC; }
                    else { x2 = x1 + 0.25 * (x2 - x1); fx2 = f(x2); }
                }
                if (Math.Abs(x1 - x2) < 1e-8 && Math.Abs(fx1 - fx2) < 1e-12) break;
            }
            return fx1 <= fx2 ? x1 : x2;
        }

        // Vecteur propre de la plus petite valeur propre d'une symétrique
        // (méthode de Jacobi) — même vecteur que V(:,end) de [U,S,V]=svd(A).
        private static double[] VecteurPropreMin(double[,] mat, int n)
        {
            var a = (double[,])mat.Clone();
            var v = new double[n, n];
            for (int i = 0; i < n; i++) v[i, i] = 1.0;

            for (int sweep = 0; sweep < 100; sweep++)
            {
                double off = 0;
                for (int i = 0; i < n - 1; i++)
                    for (int j = i + 1; j < n; j++) off += a[i, j] * a[i, j];
                if (off < 1e-22) break;

                for (int p = 0; p < n - 1; p++)
                    for (int q = p + 1; q < n; q++)
                    {
                        if (Math.Abs(a[p, q]) < 1e-15) continue;
                        double theta = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                        double t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                        if (theta == 0) t = 1;
                        double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                        for (int k = 0; k < n; k++)
                        {
                            double akp = a[k, p], akq = a[k, q];
                            a[k, p] = c * akp - s * akq;
                            a[k, q] = s * akp + c * akq;
                        }
                        for (int k = 0; k < n; k++)
                        {
                            double apk = a[p, k], aqk = a[q, k];
                            a[p, k] = c * apk - s * aqk;
                            a[q, k] = s * apk + c * aqk;
                        }
                        for (int k = 0; k < n; k++)
                        {
                            double vkp = v[k, p], vkq = v[k, q];
                            v[k, p] = c * vkp - s * vkq;
                            v[k, q] = s * vkp + c * vkq;
                        }
                    }
            }

            int imin = 0;
            for (int i = 1; i < n; i++) if (a[i, i] < a[imin, imin]) imin = i;

            var res = new double[n];
            double norm = 0;
            for (int i = 0; i < n; i++) { res[i] = v[i, imin]; norm += res[i] * res[i]; }
            norm = Math.Sqrt(norm);
            if (norm < 1e-30) throw new Echec("DLT : matrice dégénérée.");
            for (int i = 0; i < n; i++) res[i] /= norm;
            return res;
        }

        private static double[,] MulAAc(double[,] A)
        {
            int m = A.GetLength(0), n = A.GetLength(1);
            var C = new double[n, n];
            for (int j = 0; j < n; j++)
                for (int k = j; k < n; k++)
                {
                    double s = 0;
                    for (int i = 0; i < m; i++) s += A[i, j] * A[i, k];
                    C[j, k] = s; C[k, j] = s;
                }
            return C;
        }

        private static double[,] Mul(double[,] A, double[,] B)
        {
            int n = A.GetLength(0), m = B.GetLength(1), k = A.GetLength(1);
            var C = new double[n, m];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < m; j++)
                    for (int p = 0; p < k; p++) C[i, j] += A[i, p] * B[p, j];
            return C;
        }

        private static double[,] Transpose(double[,] A)
        {
            var T = new double[A.GetLength(1), A.GetLength(0)];
            for (int i = 0; i < A.GetLength(0); i++)
                for (int j = 0; j < A.GetLength(1); j++) T[j, i] = A[i, j];
            return T;
        }

        private static double[] Col(double[,] A, int j)
        {
            var c = new double[A.GetLength(0)];
            for (int i = 0; i < c.Length; i++) c[i] = A[i, j];
            return c;
        }

        private static double Norme(double[] v) => Math.Sqrt(v.Sum(x => x * x));
        private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        private static double[] Cross(double[] a, double[] b) =>
            new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        private static double[] Scale(double[] v, double s) => v.Select(x => x * s).ToArray();
        private static double[] Add(double[] a, double[] b) => new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] };
        private static double[] Normalize(double[] v) { double n = Norme(v); return Scale(v, 1.0 / n); }

        // Rotation R' = R_axis(u, a) * R (formule de Rodrigues)
        private static double[,] RotationAutourAxe(double[,] R, double[] u, double a)
        {
            double c = Math.Cos(a), s = Math.Sin(a), t = 1 - c;
            double[] uu = Normalize(u);
            double x = uu[0], y = uu[1], z = uu[2];

            double[,] Ra =
            {
                { t*x*x + c,   t*x*y - s*z, t*x*z + s*y },
                { t*x*y + s*z, t*y*y + c,   t*y*z - s*x },
                { t*x*z - s*y, t*y*z + s*x, t*z*z + c   }
            };

            return Mul(Ra, R);
        }

        private static double[,] Inverse3x3Double(double[,] A)
        {
            double det = A[0, 0] * (A[1, 1] * A[2, 2] - A[1, 2] * A[2, 1])
                       - A[0, 1] * (A[1, 0] * A[2, 2] - A[1, 2] * A[2, 0])
                       + A[0, 2] * (A[1, 0] * A[2, 1] - A[1, 1] * A[2, 0]);
            return new double[,]
            {
                {  (A[1,1]*A[2,2]-A[1,2]*A[2,1]) / det, -(A[0,1]*A[2,2]-A[0,2]*A[2,1]) / det,  (A[0,1]*A[1,2]-A[0,2]*A[1,1]) / det },
                { -(A[1,0]*A[2,2]-A[1,2]*A[2,0]) / det,  (A[0,0]*A[2,2]-A[0,2]*A[2,0]) / det, -(A[0,0]*A[1,2]-A[0,2]*A[1,0]) / det },
                {  (A[1,0]*A[2,1]-A[1,1]*A[2,0]) / det, -(A[0,0]*A[2,1]-A[0,2]*A[2,0]) / det,  (A[0,0]*A[1,1]-A[0,1]*A[1,0]) / det }
            };
        }

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}
