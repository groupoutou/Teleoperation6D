// =============================================================================
// Form1.Robot.cs — commande Niryo Ned 2 (Modbus TCP). Le mappage pixel ->
// enveloppe est normalisé (garanti dans la boîte), la cible est lissée
// (moyenne glissante) avec hystérésis, et tout mouvement passe par
// AllerVersIncrements. Le Modbus (lent) tourne hors de l'UI via Task.Run ;
// un compteur Interlocked empêche deux jogs simultanés.
// =============================================================================

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AppCamera
{
    public partial class Form1 : Form
    {
        private readonly NiryoRobot m_robot = new NiryoRobot("169.254.200.200", 5020);

        // Hauteur de travail (mm), modifiable via le formulaire
        private double zTravailMm = 150.0;

        private readonly List<double[]> m_histCible = new List<double[]>();
        private int m_jogEnCours = 0;   // 0 = libre, 1 = jog en cours (Interlocked)

        //======================================================================
        // MAPPAGE NORMALISÉ pixel -> enveloppe robot
        // Le centre des 4 coins détectés est normalisé (0..1) sur l'image puis
        // projeté linéairement dans la boîte d'enveloppe (marge de retrait de
        // MARGE_ENVELOPPE). La cible est ainsi toujours dans l'enveloppe.
        //======================================================================
        private double[] PositionRobotDepuisResultat(TraitementResult res)
        {
            double cogX = (res.CoinHG.X + res.CoinHD.X + res.CoinBD.X + res.CoinBG.X) / 4.0;
            double cogY = (res.CoinHG.Y + res.CoinHD.Y + res.CoinBD.Y + res.CoinBG.Y) / 4.0;

            double nx = Math.Max(0.0, Math.Min(1.0, cogX / Math.Max(1, res.W)));
            double ny = Math.Max(0.0, Math.Min(1.0, cogY / Math.Max(1, res.Himg)));
            if (INVERSER_AXE_X) nx = 1.0 - nx;
            if (INVERSER_AXE_Y) ny = 1.0 - ny;

            double xmin = m_robot.EnvXMin + MARGE_ENVELOPPE * (m_robot.EnvXMax - m_robot.EnvXMin);
            double xmax = m_robot.EnvXMax - MARGE_ENVELOPPE * (m_robot.EnvXMax - m_robot.EnvXMin);
            double ymin = m_robot.EnvYMin + MARGE_ENVELOPPE * (m_robot.EnvYMax - m_robot.EnvYMin);
            double ymax = m_robot.EnvYMax - MARGE_ENVELOPPE * (m_robot.EnvYMax - m_robot.EnvYMin);

            double z = Math.Max(m_robot.EnvZMin + 10, Math.Min(m_robot.EnvZMax - 10, zTravailMm));

            return new[] { xmin + nx * (xmax - xmin), ymin + ny * (ymax - ymin), z };
        }

        // Moyenne glissante de la cible (thread UI uniquement : historique cohérent)
        private double[] CibleLissee(TraitementResult res)
        {
            m_histCible.Add(PositionRobotDepuisResultat(res));
            while (m_histCible.Count > NB_FRAMES_LISSAGE)
                m_histCible.RemoveAt(0);
            return new[]
            {
                m_histCible.Average(c => c[0]),
                m_histCible.Average(c => c[1]),
                m_histCible.Average(c => c[2])
            };
        }

        //======================================================================
        // JOG AUTOMATIQUE : un incrément par tick vers la cible détectée, sans
        // clic. Le Modbus est interrogé hors de l'UI (Task.Run) ; les valeurs
        // UI (case, correction yaw) sont capturées AVANT le Task.Run.
        //======================================================================
        private void timAuto_Tick(object sender, EventArgs e)
        {
            if (!chkAuto.Checked || !m_robot.Connecte)
                return;
            if (Interlocked.CompareExchange(ref m_jogEnCours, 1, 0) != 0)
                return;

            TraitementResult res = ResultatCourant();
            if (res == null || !res.Ok)
            {
                m_histCible.Clear();
                m_jogEnCours = 0;
                return;
            }

            bool orienterAvecCamera = chkOrientCam.Checked;
            bool detrompeurTrouve = res.DetrompeurTrouve;
            double correctionYaw = res.CorrectionAppliquee;
            double[] cible = CibleLissee(res);

            Task.Run(() =>
            {
                try { ExecuterJog(cible, orienterAvecCamera, detrompeurTrouve, correctionYaw); }
                catch { }
                finally { m_jogEnCours = 0; }
            });
        }

        private void ExecuterJog(double[] c, bool orienterAvecCamera, bool detrompeurTrouve, double correctionYaw)
        {
            try
            {
                float[] pose = m_robot.LireXYZRPY();
                double dMm = Math.Sqrt(
                    Math.Pow((c[0] / 1000.0 - pose[0]) * 1000.0, 2) +
                    Math.Pow((c[1] / 1000.0 - pose[1]) * 1000.0, 2) +
                    Math.Pow((c[2] / 1000.0 - pose[2]) * 1000.0, 2));
                if (dMm < HYSTERESIS_MM) return;

                if (orienterAvecCamera && detrompeurTrouve)
                {
                    // Orientation pilotée par la caméra : roll/pitch conservés,
                    // yaw corrigé de l'angle détrompeur (rotation autour de la
                    // normale du plan, proche de l'axe outil).
                    double yawCible = pose[5] + SIGNE_YAW_CAM * correctionYaw;
                    m_robot.AllerVersIncrements(c[0], c[1], c[2],
                                                pose[3], pose[4], yawCible,
                                                garderOrientation: false, maxPas: 1);
                }
                else
                {
                    m_robot.AllerVersIncrements(c[0], c[1], c[2],
                                                0, 0, 0, garderOrientation: true, maxPas: 1);
                }
            }
            catch
            {
                m_robot.AllerVersIncrements(c[0], c[1], c[2],
                                            0, 0, 0, garderOrientation: true, maxPas: 1);
            }
        }

        //======================================================================
        // ROBOT : connexion / déconnexion (rapide, thread UI)
        //======================================================================
        private void boutConnectRobot_Click(object sender, EventArgs e)
        {
            try
            {
                if (!m_robot.Connecte)
                {
                    m_robot.Connecter();
                    boutConnectRobot.Text = "Déconnecter robot";
                    chkOrientCam.Enabled = true;

                    // La pose d'approche est capturée automatiquement à la
                    // connexion ; replacez le bras puis "Capturer approche".
                    try { m_robot.CapturerApproche(); } catch { }

                    try
                    {
                        float[] pose = m_robot.LireXYZRPY();
                        tbResultat.AppendText(Environment.NewLine +
                            "Approche capturée (J) : " + string.Join(", ", m_robot.JointsApproche.Select(v => v.ToString("F3"))) + Environment.NewLine +
                            "Pose robot (m/rad) : " + string.Join(", ", pose.Select(v => v.ToString("F3"))));
                    }
                    catch { }
                }
                else
                {
                    m_robot.Deconnecter();
                    boutConnectRobot.Text = "Connecter robot";
                    chkOrientCam.Enabled = false;
                    chkOrientCam.Checked = false;
                }
                boutVersRobot.Enabled = m_robot.Connecte && ResultatCourant() != null;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Connexion robot échouée : " + ex.Message);
            }
        }

        // Placez le bras au-dessus de la zone de travail (Niryo Studio), outil
        // vers le bas, puis capturez la pose d'approche en joints.
        private void boutCapturerApproche_Click(object sender, EventArgs e)
        {
            if (!m_robot.Connecte)
            {
                MessageBox.Show("Connectez d'abord le robot.");
                return;
            }
            try
            {
                m_robot.CapturerApproche();
                float[] j = m_robot.JointsApproche;
                MessageBox.Show("Approche capturée : J = " + string.Join(", ", j.Select(v => v.ToString("F3"))));
            }
            catch (Exception ex) { MessageBox.Show("Erreur capture : " + ex.Message); }
        }

        //======================================================================
        // TEST ENVELOPPE (hors UI) : le robot visite les 8 coins de la boîte
        // par petits incréments ; si un coin est refusé, réduisez la boîte.
        //======================================================================
        private void boutTestEnveloppe_Click(object sender, EventArgs e)
        {
            if (!m_robot.Connecte)
            {
                MessageBox.Show("Connectez d'abord le robot.");
                return;
            }

            boutTestEnveloppe.Enabled = false;
            Task.Run(() =>
            {
                string message;
                try
                {
                    var rapport = m_robot.TesterEnveloppe(20);
                    message = "Rapport enveloppe :" + Environment.NewLine + string.Join(Environment.NewLine, rapport);
                }
                catch (Exception ex) { message = "Erreur test enveloppe : " + ex.Message; }
                finally
                {
                    this.BeginInvoke(new Action(() => boutTestEnveloppe.Enabled = true));
                }
                this.BeginInvoke(new Action(() => MessageBox.Show(message)));
            });
        }

        //======================================================================
        // ALLER AU CARRÉ (hors UI) : cible lissée -> approche en joints ->
        // convergence incrémentale complète, orientation actuelle conservée.
        //======================================================================
        private void boutVersRobot_Click(object sender, EventArgs e)
        {
            if (!m_robot.Connecte)
            {
                MessageBox.Show("Connectez d'abord le robot.");
                return;
            }

            TraitementResult res = ResultatCourant();
            if (res == null || !res.Ok)
            {
                MessageBox.Show("Aucun résultat de traitement disponible.");
                return;
            }

            double[] cible = CibleLissee(res);
            boutVersRobot.Enabled = false;

            Task.Run(() =>
            {
                string message;
                try
                {
                    m_robot.AnnulerCollision();
                    if (m_robot.JointsApproche == null)
                        m_robot.CapturerApproche();
                    m_robot.AllerApproche();

                    bool atteint = m_robot.AllerVersIncrements(
                        cible[0], cible[1], cible[2], 0, 0, 0, garderOrientation: true, maxPas: 12);

                    if (atteint)
                    {
                        message = string.Format(
                            "Position atteinte : X={0:F1} Y={1:F1} Z={2:F1} mm", cible[0], cible[1], cible[2]);
                    }
                    else
                    {
                        float[] poseLue = m_robot.LireXYZRPY();
                        message =
                            m_robot.DerniereRaison + Environment.NewLine +
                            "Cible : " + string.Join(", ", cible.Select(v => v.ToString("F0"))) + " mm" + Environment.NewLine +
                            "Pose finale : " + string.Join(", ", poseLue.Select(v => v.ToString("F3"))) + Environment.NewLine +
                            "=> Ajustez l'enveloppe ou le Z travail dans le formulaire.";
                    }
                }
                catch (Exception ex)
                {
                    message = "Erreur robot : " + ex.Message;
                }
                finally
                {
                    this.BeginInvoke(new Action(() => boutVersRobot.Enabled = true));
                }
                this.BeginInvoke(new Action(() => MessageBox.Show(message)));
            });
        }
    }
}
