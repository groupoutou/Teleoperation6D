// =============================================================================
// Form1.cs — noyau du formulaire : champs partagés, constructeur, enveloppe
// robot (valeurs modifiables à la main dans le formulaire), fermeture propre.
// Les autres responsabilités sont dans les partiels :
//   Form1.Acquisition.cs  (SDK MvCameraControl)
//   Form1.Traitement.cs   (file d'images + worker + affichage annoté)
//   Form1.Robot.cs        (Modbus Niryo + jog automatique)
// =============================================================================

using MvCameraControl;
using System;
using System.Globalization;
using System.Windows.Forms;

namespace AppCamera
{
    public partial class Form1 : Form
    {
        // Calibration du mappage caméra -> robot :
        //   INVERSER_AXE_X/Y : true si le robot va à l'opposé du carré
        //   SIGNE_YAW_CAM    : +1 ou -1 selon le sens de rotation de l'outil
        internal const bool INVERSER_AXE_X = false;
        internal const bool INVERSER_AXE_Y = false;
        internal const int NB_FRAMES_LISSAGE = 5;    // moyenne glissante de la cible
        internal const double HYSTERESIS_MM = 8.0;   // arrêt du jog près de la cible
        internal const double SIGNE_YAW_CAM = 1.0;
        internal const double MARGE_ENVELOPPE = 0.10;

        public Form1()
        {
            InitializeComponent();

            SDKSystem.Initialize();
            RefreshDeviceList();
            AfficherEnveloppe();
            DemarrerTraitement();
        }

        //======================================================================
        // ENVELOPPE : valeurs affichées dans le formulaire, modifiables à la
        // main puis appliquées au robot par le bouton "Appliquer".
        //======================================================================
        private void AfficherEnveloppe()
        {
            tbEnvXMin.Text = m_robot.EnvXMin.ToString("F0", CultureInfo.InvariantCulture);
            tbEnvXMax.Text = m_robot.EnvXMax.ToString("F0", CultureInfo.InvariantCulture);
            tbEnvYMin.Text = m_robot.EnvYMin.ToString("F0", CultureInfo.InvariantCulture);
            tbEnvYMax.Text = m_robot.EnvYMax.ToString("F0", CultureInfo.InvariantCulture);
            tbEnvZMin.Text = m_robot.EnvZMin.ToString("F0", CultureInfo.InvariantCulture);
            tbEnvZMax.Text = m_robot.EnvZMax.ToString("F0", CultureInfo.InvariantCulture);
            tbZTravail.Text = zTravailMm.ToString("F0", CultureInfo.InvariantCulture);
        }

        private void boutAppliquerEnv_Click(object sender, EventArgs e)
        {
            double xMin, xMax, yMin, yMax, zMin, zMax, zTravail;
            bool ok = true;
            ok &= LireDouble(tbEnvXMin, "X min", out xMin);
            ok &= LireDouble(tbEnvXMax, "X max", out xMax);
            ok &= LireDouble(tbEnvYMin, "Y min", out yMin);
            ok &= LireDouble(tbEnvYMax, "Y max", out yMax);
            ok &= LireDouble(tbEnvZMin, "Z min", out zMin);
            ok &= LireDouble(tbEnvZMax, "Z max", out zMax);
            ok &= LireDouble(tbZTravail, "Z travail", out zTravail);
            if (!ok) return;

            if (xMin >= xMax || yMin >= yMax || zMin >= zMax)
            {
                MessageBox.Show(
                    "Bornes invalides : chaque minimum doit être inférieur au maximum." + Environment.NewLine +
                    $"X [{xMin:F0} ; {xMax:F0}]  Y [{yMin:F0} ; {yMax:F0}]  Z [{zMin:F0} ; {zMax:F0}]");
                return;
            }

            m_robot.EnvXMin = xMin; m_robot.EnvXMax = xMax;
            m_robot.EnvYMin = yMin; m_robot.EnvYMax = yMax;
            m_robot.EnvZMin = zMin; m_robot.EnvZMax = zMax;
            zTravailMm = zTravail;
        }

        private static bool LireDouble(TextBox tb, string nom, out double valeur)
        {
            if (double.TryParse(tb.Text.Trim().Replace(',', '.'),
                                NumberStyles.Float, CultureInfo.InvariantCulture, out valeur))
                return true;
            MessageBox.Show($"Valeur « {nom} » invalide : \"{tb.Text}\".");
            return false;
        }

        //======================================================================
        // FERMETURE : arrêt acquisition, fin du worker de traitement, robot, SDK
        //======================================================================
        private void boutQuit_Click(object sender, EventArgs e)
        {
            if (m_acqImg)
                boutStop_Click(sender, e);

            m_thActif = false;
            if (acquisitionThread != null)
            {
                evtAcquisition.Set();
                acquisitionThread.Join();
            }

            m_fileTraitement.CompleteAdding();
            if (m_threadTraitement != null)
                m_threadTraitement.Join(3000);

            if (device != null)
            {
                device.Close();
                device.Dispose();
            }

            if (m_robot != null && m_robot.Connecte)
                m_robot.Deconnecter();

            timAuto.Stop();

            SDKSystem.Finalize();

            this.Close();
        }
    }
}
