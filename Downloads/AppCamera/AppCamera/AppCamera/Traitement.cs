// =============================================================================
// TraitementCarre.cs
// Traduction fidèle du script MATLAB proto.m en C# pur (System.Drawing seulement)
// Chaîne : gris → seuil 250 → imfill → bwareafilt(1) → Canny → Hough →
//          houghpeaks/houghlines (FillGap=30, MinLength=50) → 4 plus longues
//          droites → intersections → coins HG/HD/BD/BG → homographie (DLT)
//          → focale (contrainte de Zhang + fminsearch) → pose (R, t, angles)
//          → rectification de la vue binaire.
// Aucune bibliothèque de vision : uniquement System.Drawing + maths maison.
// Nécessite AllowUnsafeBlocks dans les options du projet.
// =============================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;

namespace AppCamera
{
    //--------------------------------------------------------------------------
    // Résultat complet du traitement (équivalent des sorties MATLAB)
    //--------------------------------------------------------------------------
    public class TraitementResult
    {
        public bool Ok;
        public string Erreur;

        public bool[] Binaire;      // BWhole  (seuil > 250)
        public bool[] Plein;        // BW      (trous remplis, plus grande tache)
        public bool[] Contours;     // E       (Canny)
        public List<Segment> Droites;      // toutes les droites Hough
        public List<Segment> Longues4;     // 4 plus longues
        public List<PointF> Intersections; // intersections épurées
        public PointF CoinHG, CoinHD, CoinBD, CoinBG;

        public double[,] H;         // homographie 3x3 normalisée (H33 = 1)
        public double Focale;       // focale estimée (px)
        public double[,] R;         // rotation 3x3
        public double[] t;          // translation 3
        public double Yaw, Pitch, Roll; // radians

        public bool[] Rectifie;     // image binaire BWhole rectifiée (avant imfill)
        public bool[] RectifiePlein;// image BW rectifiée (après imfill), au cas où
        public double AngleDetrompeur;  // radians, atan2(dx, dy), dx/dy = centroid du
                                        // carré - centroid du détrompeur
        public bool DetrompeurTrouve;   // false = trou non détecté (angle = NaN)
        public int TailleDetrompeur;    // surface du détrompeur en pixels (diagnostic)
        public double CorrectionAppliquee;  // rotation ajoutée à R autour de r3 (rad)

        // --- Position 3D du carré (frame caméra), déduite du COG ---------------
        // XpCarre/YpCarre : coordonnées du COG dans le plan du carré (0..270)
        // PositionCarre : (X, Y, Z) en mm dans le repère caméra.
        // X, Y viennent du COG repassé par inv(H) dans le plan du carré ;
        // Z vient de la "taille" : la pose (homographie) donne la profondeur
        // du plan du carré, cohérente avec la taille apparente.
        public double XpCarre, YpCarre;     // position du COG sur le carré (unités carré)
        public double[] PositionCarre;      // X, Y, Z en mm, repère caméra
        public PointF CentreCarre;      // centroid du carré rectifié
        public PointF CentreDetrompeur; // centroid du détrompeur rectifié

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

        //======================================================================
        // POINT D'ENTRÉE : equivalent de tout le script proto.m
        //======================================================================
        public static TraitementResult Traiter(Bitmap bmp)
        {
            var res = new TraitementResult();

            // --- Lecture / rgb2gray --------------------------------------------
            int w = bmp.Width, h = bmp.Height;
            res.W = w; res.Himg = h;

            double[] gray;
            {
                var bmd = bmp.LockBits(new Rectangle(0, 0, w, h),
                    ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                try
                {
                    gray = new double[w * h];
                    unsafe
                    {
                        byte* p = (byte*)bmd.Scan0;
                        int stride = bmd.Stride;
                        for (int y = 0; y < h; y++)
                        {
                            byte* row = p + y * stride;
                            for (int x = 0; x < w; x++)
                            {
                                byte b = row[3 * x], g = row[3 * x + 1], r = row[3 * x + 2];
                                gray[y * w + x] = 0.299 * r + 0.587 * g + 0.114 * b;
                            }
                        }
                    }
                }
                finally { bmp.UnlockBits(bmd); }
            }

            // --- Binarisation : BWhole = gray > 250 ------------------------------
            bool[] BWhole = new bool[w * h];
            for (int i = 0; i < gray.Length; i++) BWhole[i] = gray[i] > 250;

            if (!BWhole.Any(b => b))
                throw new Echec("Aucun pixel > 250 : carré non visible ou surexposé.");

            // --- BW = imfill(BWhole,'holes') --------------------------------------
            bool[] BW = RemplirTrous(BWhole, w, h);

            // --- BW = bwareafilt(BW,1) ---------------------------------------------
            BW = PlusGrandeComposante(BW, w, h);

            // --- E = edge(BW,'canny') -----------------------------------------------
            bool[] E = Canny(BW, w, h);

            // --- Hough + houghpeaks(20, 0.3*max) + houghlines(FillGap=30, MinLength=50)
            List<Segment> lignes = HoughLignes(E, w, h,
                nbPics: 20, seuilRelatif: 0.3, fillGap: 30, minLength: 50);

            if (lignes.Count < 2)
                throw new Echec("Pas assez de droites détectées (Hough).");

            // --- 4 plus longues droites ------------------------------------------
            List<Segment> longues = lignes
                .OrderByDescending(s => s.Longueur)
                .Take(4)
                .ToList();

            // --- Représentation a x + b y + c = 0 --------------------------------
            var ABC = new List<double[]>();
            foreach (var s in longues)
            {
                double x1 = s.P1.X, y1 = s.P1.Y, x2 = s.P2.X, y2 = s.P2.Y;
                ABC.Add(new[] { y1 - y2, x2 - x1, x1 * y2 - x2 * y1 });
            }

            // --- Intersections 2x2 ------------------------------------------------
            var pts = new List<PointF>();
            for (int i = 0; i < ABC.Count - 1; i++)
            {
                for (int j = i + 1; j < ABC.Count; j++)
                {
                    double det = ABC[i][0] * ABC[j][1] - ABC[i][1] * ABC[j][0];
                    if (Math.Abs(det) < 1e-6) continue;
                    double ux = (-ABC[i][2] * ABC[j][1] + ABC[i][1] * ABC[j][2]) / det;
                    double uy = (-ABC[i][0] * ABC[j][2] + ABC[i][2] * ABC[j][0]) / det;
                    if (ux >= 1 && ux <= w && uy >= 1 && uy <= h)   // intersections dans l'image
                        pts.Add(new PointF((float)Math.Round(ux), (float)Math.Round(uy)));
                }
            }
            // pts = unique(round(pts),'rows')
            pts = pts.GroupBy(p => new { X = (int)p.X, Y = (int)p.Y })
                     .Select(g => g.First()).ToList();

            if (pts.Count < 4)
                throw new Echec("Moins de 4 intersections détectées.");

            // --- >4 intersections : garder les 4 plus éloignées du centre (moyenne)
            if (pts.Count > 4)
            {
                float cx = pts.Average(p => p.X), cy = pts.Average(p => p.Y);
                pts = pts.OrderByDescending(p => (p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy))
                         .Take(4).ToList();
            }

            // --- Réordonnancement : coin HG, HD, BD, BG ---------------------------
            int iHG = 0, iHD = 0, iBD = 0, iBG = 0;
            double sMin = double.MaxValue, sMax = -double.MaxValue;
            double dMin = double.MaxValue, dMax = -double.MaxValue;
            for (int k = 0; k < pts.Count; k++)
            {
                double s = pts[k].X + pts[k].Y;   // min s = HG, max s = BD
                double d = pts[k].X - pts[k].Y;   // min d = BG, max d = HD
                if (s < sMin) { sMin = s; iHG = k; }
                if (s > sMax) { sMax = s; iBD = k; }
                if (d < dMin) { dMin = d; iBG = k; }
                if (d > dMax) { dMax = d; iHD = k; }
            }
            var P_i = new PointF[] { pts[iHG], pts[iHD], pts[iBD], pts[iBG] };

            // --- Points réels : carré 270 x 270 ----------------------------------
            double[,] P_r =
            {
                {   0,   0 },
                { 270,   0 },
                { 270, 270 },
                {   0, 270 }
            };

            // --- Homographie DLT (A 8x9, vecteur propre min de A'*A, Jacobi) -----
            double[,] A = new double[8, 9];
            for (int i = 0; i < 4; i++)
            {
                double X = P_r[i, 0], Y = P_r[i, 1];
                double u = P_i[i].X, v = P_i[i].Y;
                int li = 2 * i;
                A[li, 0] = -X; A[li, 1] = -Y; A[li, 2] = -1; A[li, 6] = X * u; A[li, 7] = Y * u; A[li, 8] = u;
                A[li+ 1, 3] = -X; A[li + 1, 4] = -Y; A[li + 1, 5] = -1; A[li + 1, 6] = X * v; A[li + 1, 7] = Y * v; A[li + 1, 8] = v;
            }

            double[] hv = VecteurPropreMin(MulAAc(A), 9);   // = h = V(:,end) de [U,S,V]=svd(A)

            double[,] H = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    H[i, j] = hv[3 * i + j];      // reshape(h,3,3)' : H(i,j) = h(i*3 + j)
            double h33 = H[2, 2];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) H[i, j] /= h33;

            // --- Focale : contrainte de Zhang + fminsearch ------------------------
            int cxp = w / 2, cyp = h / 2;
            double[] h1 = { H[0, 0], H[1, 0], H[2, 0] };
            double[] h2 = { H[0, 1], H[1, 1], H[2, 1] };

            // e = (h1' * B * h2)^2 avec B = inv(K)' * inv(K) = diag(1/f^2, 1/f^2, 1)
            Func<double, double> errFun = f =>
            {
                double hf = (h1[0] * h2[0] + h1[1] * h2[1]) / (f * f) + h1[2] * h2[2];
                return hf * hf;
            };
            double focale = Fminsearch(errFun, 1000);   // f0 = 1000

            if (double.IsNaN(focale) || focale <= 0)
                throw new Echec("Focale non estimable (contrainte dégénérée).");

            // --- Pose : Bpose = inv(K) * H ---------------------------------------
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

            double[] r1 = Scale(b1, lambda);
            double[] r2 = Scale(b2, lambda);

            // Projection sur SO(3) (équivalent de U*V' après SVD sur une rot. quasi
            // pure : Gram-Schmidt de r2 sur r1 puis r3 = r1 x r2).
            r1 = Normalize(r1);
            r2 = Normalize(Add(r2, Scale(r1, -Dot(r2, r1))));
            double[] r3 = Cross(r1, r2);

            double[,] R = { { r1[0], r2[0], r3[0] },
                            { r1[1], r2[1], r3[1] },
                            { r1[2], r2[2], r3[2] } };

            double[] t = Scale(b3, lambda);

            // --- Rectification : projective2d(inv(H)') + imwarp ------------------
            // imwarp applique la transformée T (entrée -> sortie) par échantillonnage
            // inverse : x_in = T^-1 * (u_out, v_out, 1) = H' * (u, v, 1)  car T = inv(H)'.
            // T = inv(H)', donc T^-1 = H' : échantillonnage inverse direct
            // Comme dans le script MATLAB final : imwarp s'applique à BWhole
            // (l'image binarisée AVANT le remplissage des trous).
            bool[] rectifie = new bool[w * h];
            bool[] rectifiePlein = new bool[w * h];
            double[,] TinvMat = Transpose(H);   // = H'
            for (int v = 0; v < h; v++)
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
                        rectifie[v * w + u] = BWhole[yi * w + xi];   // imwarp(BWhole, Tinv)
                        rectifiePlein[v * w + u] = BW[yi * w + xi];
                    }
                }
            }

            // --- Détrompeur ---------------------------------------------------------

            // img_rect = bwareafilt(img_rect,1) : plus grande composante de la vue rectifiée
            bool[] imgRect = PlusGrandeComposante(rectifie, w, h);

            // centroids de la région carrée
            Centroid(imgRect, w, h, out double cxCarre, out double cyCarre);

            // --- Position 3D du COG du carré (frame caméra) -----------------------
            // 1) COG pixel -> coordonnées plan (Xp, Yp) via inv(H)
            double[,] Hinv2 = Inverse3x3Double(H);
            double su = Hinv2[0, 0] * cxCarre + Hinv2[0, 1] * cyCarre + Hinv2[0, 2];
            double sv = Hinv2[1, 0] * cxCarre + Hinv2[1, 1] * cyCarre + Hinv2[1, 2];
            double sw = Hinv2[2, 0] * cxCarre + Hinv2[2, 1] * cyCarre + Hinv2[2, 2];
            if (Math.Abs(sw) < 1e-12) throw new Echec("inv(H) : COG non projetable.");
            double Xp = su / sw, Yp = sv / sw;   // 0..270 (unités du carré)

            // 2) Point du plan (Xp, Yp, 0) -> repère caméra : P = r1*Xp + r2*Yp + t.
            //    Le Z obtenu EST la profondeur du plan : c'est l'information
            //    "distance depuis la taille apparente" portée par l'homographie.
            double[] Pcam =
            {
                r1[0] * Xp + r2[0] * Yp + t[0],
                r1[1] * Xp + r2[1] * Yp + t[1],
                r1[2] * Xp + r2[2] * Yp + t[2]
            };

            // 3) Passage en mm : le carré réel mesure COTE_CARRE_MM mm (côté 270).
            const double COTE_CARRE_MM = 270.0;
            double[] PcamMM = Scale(Pcam, COTE_CARRE_MM);

            // --- Détrompeur : méthode robuste ------------------------------------
            // Le détrompeur = les pixels REMPLIS par imfill, c'est-à-dire la
            // différence entre BW (après imfill) et BWhole (avant imfill),
            // calculée dans l'image ORIGINALE. On prend la plus grande composante
            // puis on projette son centroid dans la vue rectifiée par T = inv(H)'.
            // (L'ancienne méthode "plus grand trou de img_rect" échouait quand le
            // détrompeur touche le bord du carré ou que ses pixels dépassent 250.)
            // Si les pixels du trou passent le seuil (réflexion), le trou n'est
            // plus fermé et imfill ne le remplit plus : DifferenceDetrompeur
            // réessaie avec un seuil plus haut (252, 254) et une fermeture
            // morphologique avant imfill. La chaîne principale (H, pose) reste
            // calculée au seuil 250, fidèle au script MATLAB.
            bool[] detrompeurImg = DifferenceDetrompeur(gray, w, h, BW, BWhole);
            if (detrompeurImg != null)
                detrompeurImg = PlusGrandeComposante(detrompeurImg, w, h);

            int tailleDet = 0;
            double cxDet = cxCarre, cyDet = cyCarre;
            double cxHole = cxCarre, cyHole = cyCarre;
            bool detOk = detrompeurImg != null &&
                         Centroid(detrompeurImg, w, h, out cxHole, out cyHole);
            if (detOk)
            {
                tailleDet = CompterPixels(detrompeurImg);

                // Projection centroid trou -> vue rectifiée : q = T * p, T = inv(H)'
                double[,] Tmat = Transpose(Inverse3x3Double(H));
                double qx = Tmat[0, 0] * cxHole + Tmat[0, 1] * cyHole + Tmat[0, 2];
                double qy = Tmat[1, 0] * cxHole + Tmat[1, 1] * cyHole + Tmat[1, 2];
                double qw = Tmat[2, 0] * cxHole + Tmat[2, 1] * cyHole + Tmat[2, 2];
                if (Math.Abs(qw) > 1e-12)
                {
                    cxDet = qx / qw;
                    cyDet = qy / qw;
                }
                else detOk = false;
            }

            // Fallback : si la différence imfill est vide (trou non fermé), on
            // retente avec la recherche du plus grand trou de la vue rectifiée.
            if (!detOk)
            {
                bool[] detrompeurFb = TrouPlusGrand(imgRect, w, h);
                detOk = Centroid(detrompeurFb, w, h, out cxDet, out cyDet);
                if (detOk) tailleDet = CompterPixels(detrompeurFb);
            }

            double dx = cxCarre - cxDet;
            double dy = cyCarre - cyDet;
            double angleDetrompeur = Math.Atan2(dx, dy);   // atan2(dx,dy) comme en MATLAB
            if (!detOk) angleDetrompeur = double.NaN;      // pas de détrompeur visible

            // Angle "corrigé" : l'homographie a été construite avec le détrompeur
            // non pris en compte. Le vecteur COG carré -> COG détrompeur décrit
            // l'orientation réelle du carré dans son plan. On redresse la pose R
            // en tournant autour de la normale du plan (r3) pour amener le
            // détrompeur dans la direction de référence voulu (ici : vers le haut
            // de l'image rectifiée, soit dy < 0 => angle de référence -90°).
            // Si le détrompeur doit pointer ailleurs, changer AngleReference.
            double AngleReference = -Math.PI / 2.0;
            double correction = detOk ? AngleReference - angleDetrompeur : 0.0;

            double[,] Rcorr = RotationAutourAxe(R, r3, correction);

            // --- Angles d'Euler (yaw/pitch/roll), après correction détrompeur ---
            double yaw = Math.Atan2(Rcorr[1, 0], Rcorr[0, 0]);
            double pitch = Math.Atan2(-Rcorr[2, 0], Math.Sqrt(Rcorr[2, 1] * Rcorr[2, 1] + Rcorr[2, 2] * Rcorr[2, 2]));
            double roll = Math.Atan2(Rcorr[2, 1], Rcorr[2, 2]);

            res.Ok = true;
            res.Binaire = BWhole; res.Plein = BW; res.Contours = E;
            res.Droites = lignes; res.Longues4 = longues;
            res.Intersections = pts;
            res.CoinHG = P_i[0]; res.CoinHD = P_i[1]; res.CoinBD = P_i[2]; res.CoinBG = P_i[3];
            res.H = H; res.Focale = focale;
            res.R = Rcorr; res.t = t;
            res.Yaw = yaw; res.Pitch = pitch; res.Roll = roll;
            res.Rectifie = rectifie;
            res.RectifiePlein = rectifiePlein;
            res.AngleDetrompeur = angleDetrompeur;
            res.DetrompeurTrouve = detOk;
            res.TailleDetrompeur = tailleDet;
            res.CorrectionAppliquee = correction;
            res.CentreCarre = new PointF((float)cxCarre, (float)cyCarre);
            res.CentreDetrompeur = new PointF((float)cxDet, (float)cyDet);
            res.XpCarre = Xp; res.YpCarre = Yp;
            res.PositionCarre = PcamMM;
            return res;
        }

        //======================================================================
        // Détrompeur : différence imfill (BW && !masque) dans l'image originale.
        // Si les pixels du trou passent le seuil (réflexion), le trou rempli est
        // réduit (croissant biaisé) voire vide : on essaie plusieurs candidats
        // (seuil 250 fidèle MATLAB, puis 252 / 254 avec fermeture morphologique
        // 3x3 avant imfill) et on garde le plus grand trou rempli : monter le
        // seuil restitue les pixels du trou enlevés par la réflexion. Garde-fou :
        // le détrompeur reste petit devant le carré (≤ 50 % de sa surface).
        //======================================================================
        private const int SEUIL_GRIS = 250;
        private const int MIN_PIXELS_DETROMPEUR = 20;

        private static bool[] DifferenceDetrompeur(double[] gray, int w, int h,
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
                    for (int i = 0; i < gray.Length; i++) masque[i] = gray[i] > essai.seuil;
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

        //======================================================================
        // Fermeture morphologique 3x3 (dilatation puis érosion, 8-connexe) :
        // rebouche les petits manques dans le masque blanc pour que imfill
        // referme le détrompeur même si quelques pixels dépassent le seuil.
        //======================================================================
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

        //======================================================================
        // Centroid d'une composante (égivalent de regionprops 'Centroid')
        //======================================================================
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

        //======================================================================
        // Plus grand TROU d'une image binaire : plus grande composante du
        // complément non connectée à la bordure (le trou, pas le fond externe).
        // Équivalent de bwareafilt(imcomplement(img_rect),1) restreint à l'intérieur.
        //======================================================================
        private static bool[] TrouPlusGrand(bool[] img, int w, int h)
        {
            // BFS depuis la bordure sur le complément : marque le fond externe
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

            // Composantes du complément restantes = trous. On garde la plus grande.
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
        private static bool[] RemplirTrous(bool[] bw, int w, int h)
        {
            // fond = ~bw ; on marque par BFS 4-connexe le fond accessible
            // depuis la bordure. Le reste est un trou -> devient objet.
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

        //======================================================================
        // bwareafilt(BW,1) : plus grande composante connexe (4-connexe)
        //======================================================================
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

        //======================================================================
        // edge(BW,'canny') : Gaussien 5x5 (sigma≈1.4), Sobel, NMS, hystérésis
        // Seuils dans l'esprit de MATLAB sur image logique : 70% / 40% du spectre
        // des magnitudes non nulles.
        //======================================================================
        private static bool[] Canny(bool[] bw, int w, int h)
        {
            double[] img = new double[w * h];
            for (int i = 0; i < bw.Length; i++) img[i] = bw[i] ? 1.0 : 0.0;

            // --- lissage gaussien 5x5 (comme le pré-traitement de edge/canny)
            double[,] g5 =
            {
                {2, 4,  5,  4,  2},
                {4, 9, 12,  9,  4},
                {5,12, 15, 12,  5},
                {4, 9, 12,  9,  4},
                {2, 4,  5,  4,  2}
            };
            double[] lis = new double[w * h];
            for (int y = 0; y < h; y++)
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

            double MagAt(double[] m, int ww, int hh, int xx, int yy)
            {
                if (xx < 1 || xx >= ww - 1 || yy < 1 || yy >= hh - 1) return 0;
                return m[yy * ww + xx];
            }

            // --- gradient Sobel
            double[] mag = new double[w * h];
            double[] dir = new double[w * h];
            for (int y = 1; y < h - 1; y++)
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

            // --- seuils (70% du spectre, puis 40% du seuil haut)
            var mags = mag.Where(m => m > 0).OrderBy(m => m).ToList();
            double high = mags.Count > 0 ? mags[(int)Math.Floor(0.7 * (mags.Count - 1))] : 0;
            double low = high * 0.4;

            // --- suppression des non-maxima
            var nms = new double[w * h];
            for (int y = 1; y < h - 1; y++)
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

            // --- hystérésis (BFS depuis les contours forts)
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

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

        //======================================================================
        // hough + houghpeaks + houghlines
        //======================================================================
        private static List<Segment> HoughLignes(bool[] edge, int w, int h,
            int nbPics, double seuilRelatif, int fillGap, int minLength)
        {
            double diag = Math.Sqrt(w * w + h * h);
            int nbTheta = 180;                                    // theta = 0°..179°, pas 1°
            int nbRho = (int)Math.Ceiling(2 * diag) + 1;          // rho ∈ [-diag, diag], pas 1
            int[,] Hacc = new int[nbRho, nbTheta];

            double[] cosT = new double[nbTheta], sinT = new double[nbTheta];
            for (int t = 0; t < nbTheta; t++)
            {
                double th = t * Math.PI / 180.0;
                cosT[t] = Math.Cos(th); sinT[t] = Math.Sin(th);
            }

            var px = new List<int>();
            var py = new List<int>();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (edge[y * w + x]) { px.Add(x); py.Add(y); }

            if (px.Count == 0) throw new Echec("Aucun pixel de contour (Canny).");

            // --- accumulateur
            for (int k = 0; k < px.Count; k++)
                for (int t = 0; t < nbTheta; t++)
                {
                    int ri = (int)Math.Round(px[k] * cosT[t] + py[k] * sinT[t]) + (int)diag;
                    if (ri >= 0 && ri < nbRho) Hacc[ri, t]++;
                }

            double seuil = seuilRelatif * Max2D(Hacc);

            // --- houghpeaks : maxima locaux > seuil, puis suppression de voisinage 5x5
            var pics = new List<(int rho, int theta)>();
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
                pics.Add((bestR, bestT));
                for (int dr = -2; dr <= 2; dr++)
                    for (int dt = -2; dt <= 2; dt++)
                    {
                        int rr = Clamp(bestR + dr, 0, nbRho - 1), tt = Clamp(bestT + dt, 0, nbTheta - 1);
                        masque.Add(rr * nbTheta + tt);
                    }
            }

            if (pics.Count == 0) throw new Echec("Aucun pic dans l'accumulateur de Hough.");

            // --- houghlines : pixels proches de la droite, puis segments
            var lignes = new List<Segment>();
            foreach (var pic in pics)
            {
                double rho = pic.rho - diag;
                double theta = pic.theta * Math.PI / 180.0;
                double c = Math.Cos(theta), s = Math.Sin(theta);

                // pixels du contour sur la droite (tolérance 1 pixel, comme MATLAB)
                var lp = new List<(int x, int y)>();
                for (int k = 0; k < px.Count; k++)
                {
                    double rhoPix = px[k] * c + py[k] * s;
                    if (Math.Abs(rhoPix - rho) <= 0.5)
                        lp.Add((px[k], py[k]));
                }
                if (lp.Count < 2) continue;

                // direction locale de la droite : perpendiculaire au normal (c,s),
                // orientée pour croître en y (comme la base linéaire de houghlines)
                double dx = -s, dy = c;
                if (dy < 0 || (Math.Abs(dy) < 1e-12 && dx < 0)) { dx = -dx; dy = -dy; }

                double coord((int x, int y) p) => p.x * dx + p.y * dy;

                lp.Sort((a, b) => coord(a).CompareTo(coord(b)));

                // découpage selon FillGap (30 px) le long de la droite
                double? last = null;
                var seg = new List<(int x, int y)>();
                var segments = new List<List<(int x, int y)>>();
                foreach (var p in lp)
                {
                    double cc = coord(p);
                    if (last.HasValue && cc - last.Value > fillGap)
                    {
                        segments.Add(seg);
                        seg = new List<(int x, int y)>();
                    }
                    seg.Add(p);
                    last = cc;
                }
                segments.Add(seg);

                foreach (var sg in segments)
                {
                    var p1 = sg.First();
                    var p2 = sg.Last();
                    double L = Math.Sqrt((p2.x - p1.x) * (p2.x - p1.x) + (p2.y - p1.y) * (p2.y - p1.y));
                    if (L >= minLength)
                        lignes.Add(new Segment { P1 = new PointF(p1.x, p1.y), P2 = new PointF(p2.x, p2.y), Longueur = L });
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

        //======================================================================
        // fminsearch unidimensionnel (Nelder-Mead simplifié, f0 = 1000)
        //======================================================================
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

        //======================================================================
        // Vecteur propre associé à la plus petite valeur propre d'une matrice
        // symétrique (ici A'*A, 9x9) par la méthode de Jacobi. Convergence rapide
        // et simple ; donne le même vecteur que V(:,end) de [U,S,V]=svd(A).
        //======================================================================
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

        /// A'*A pour la matrice 8x9 du DLT.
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

        //======================================================================
        // Petites opérations matricielles
        //======================================================================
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

        //======================================================================
        // Rotation d'une matrice 3x3 autour d'un axe unitaire u, d'angle a :
        // formule de Rodrigues. R' = R_axis * R.
        //======================================================================
        private static double[,] RotationAutourAxe(double[,] R, double[] u, double a)
        {
            double c = Math.Cos(a), s = Math.Sin(a), t = 1 - c;
            double[] uu = Normalize(u);
            double x = uu[0], y = uu[1], z = uu[2];

            // matrice élémentaire de rotation autour de u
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
    }
}
