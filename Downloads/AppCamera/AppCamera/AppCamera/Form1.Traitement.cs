// =============================================================================
// Form1.Traitement.cs — file d'images (capacité 1) + worker dédié. Le calcul
// lourd (TraitementCarre.Traiter) tourne hors du thread d'acquisition et hors
// de l'UI : l'acquisition n'est jamais ralentie et l'interface reste réactive.
// =============================================================================

using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using System.Windows.Forms;

namespace AppCamera
{
    public partial class Form1 : Form
    {
        // --- Résultat partagé + file d'images ----------------------------------
        private TraitementResult m_dernierResultat = null;
        private readonly object resLock = new object();
        private readonly BlockingCollection<Bitmap> m_fileTraitement = new BlockingCollection<Bitmap>(1);
        private Thread m_threadTraitement = null;

        private TraitementResult ResultatCourant()
        {
            lock (resLock) { return m_dernierResultat; }
        }

        //======================================================================
        // WORKER DE TRAITEMENT : consomme la file, une image à la fois
        //======================================================================
        private void DemarrerTraitement()
        {
            m_threadTraitement = new Thread(BoucleTraitement) { IsBackground = true };
            m_threadTraitement.Start();
        }

        private void BoucleTraitement()
        {
            foreach (Bitmap bmp in m_fileTraitement.GetConsumingEnumerable())
            {
                using (bmp)
                    TraiterBitmap(bmp);
            }
        }

        private void TraiterBitmap(Bitmap bmp)
        {
            try
            {
                TraitementResult res = TraitementCarre.Traiter(bmp);

                lock (resLock) { m_dernierResultat = res; }

                // Image annotée créée tant que bmp est encore vivant
                Bitmap vue = DessinerResultat(bmp, res);

                this.BeginInvoke(new Action(() => AfficherResultat(res, vue)));
            }
            catch (TraitementCarre.Echec) { }
            catch (Exception ex) { Console.WriteLine(ex.Message); }
        }

        //======================================================================
        // AFFICHAGE (thread UI, via BeginInvoke)
        //======================================================================
        private void AfficherResultat(TraitementResult res, Bitmap vue)
        {
            var ancienne = pbResultat.Image;
            pbResultat.Image = vue;
            if (ancienne != null) ancienne.Dispose();

            tbResultat.Text =
                $"Coin HG : {res.CoinHG.X:F0}, {res.CoinHG.Y:F0}" + Environment.NewLine +
                $"Coin HD : {res.CoinHD.X:F0}, {res.CoinHD.Y:F0}" + Environment.NewLine +
                $"Coin BD : {res.CoinBD.X:F0}, {res.CoinBD.Y:F0}" + Environment.NewLine +
                $"Coin BG : {res.CoinBG.X:F0}, {res.CoinBG.Y:F0}" + Environment.NewLine +
                $"Homographie H(1,1) : {res.H[0, 0]:F4}, focale : {res.Focale:F1} px" + Environment.NewLine +
                $"Pos carré (cam) : {res.PositionCarre[0]:F0}, {res.PositionCarre[1]:F0}, {res.PositionCarre[2]:F0} mm" + Environment.NewLine +
                (res.DetrompeurTrouve
                    ? $"Angle détrompeur : {res.AngleDetrompeur * 180 / Math.PI:F1} ° ({res.TailleDetrompeur} px)"
                    : "Détrompeur : non détecté") + Environment.NewLine +
                $"Yaw {res.Yaw * 180 / Math.PI:F1}°  Pitch {res.Pitch * 180 / Math.PI:F1}°  Roll {res.Roll * 180 / Math.PI:F1}°";

            boutVersRobot.Enabled = m_robot.Connecte;
        }

        //======================================================================
        // Annotation : droites vertes + 4 coins
        //======================================================================
        private static Bitmap DessinerResultat(Bitmap src, TraitementResult res)
        {
            var bmp = new Bitmap(src.Width, src.Height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.DrawImage(src, 0, 0, src.Width, src.Height);

                using (var pen = new Pen(Color.Green, 2))
                    foreach (var s in res.Longues4)
                        g.DrawLine(pen, s.P1, s.P2);

                Action<PointF, Color> marque = (p, coul) =>
                {
                    using (var pen2 = new Pen(coul, 3))
                        g.DrawRectangle(pen2, p.X - 6, p.Y - 6, 12, 12);
                };
                marque(res.CoinHG, Color.Red);
                marque(res.CoinHD, Color.Green);
                marque(res.CoinBD, Color.Blue);
                marque(res.CoinBG, Color.Yellow);
            }
            return bmp;
        }
    }
}
