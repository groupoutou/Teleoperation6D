// =============================================================================
// Form1.cs — Acquisition caméra Hikrobot + traitement carré + commande Niryo Ned 2
// Dépendances : MvCameraControl (SDK), EasyModbus (NuGet), AllowUnsafeBlocks.
// =============================================================================

using MvCameraControl;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AppCamera
{
    public partial class Form1 : Form
    {
        // --- Acquisition caméra ------------------------------------------------
        private readonly DeviceTLayerType enumTLayerType = DeviceTLayerType.MvGigEDevice;
        private List<IDeviceInfo> deviceInfoList = new List<IDeviceInfo>();
        private IDevice device = null;
        private Thread acquisitionThread = null;
        private volatile bool m_acqImg = false;
        private volatile bool m_thActif = true;
        private readonly AutoResetEvent evtAcquisition = new AutoResetEvent(false);
        private IntPtr m_hDisplay = IntPtr.Zero;

        // --- Traitement + robot ------------------------------------------------
        private TraitementResult m_dernierResultat = null;
        private readonly object resLock = new object();
        private int m_compteurFrames = 0;
        private readonly NiryoRobot m_robot = new NiryoRobot("169.254.200.200", 5020);

        // --- Jog automatique -----------------------------------------------------
        private bool m_enCours = false;
        private readonly List<double[]> m_histCible = new List<double[]>();

        // Calibration du mappage caméra -> robot :
        //   INVERSER_AXE_X/Y : true si le robot va à l'opposé du carré
        //   SIGNE_YAW_CAM    : +1 ou -1 selon le sens de rotation de l'outil
        private const bool INVERSER_AXE_X = false;
        private const bool INVERSER_AXE_Y = false;
        private const int NB_FRAMES_LISSAGE = 5;    // moyenne glissante de la cible
        private const double HYSTERESIS_MM = 8.0;   // arrêt du jog près de la cible
        private const double SIGNE_YAW_CAM = 1.0;

        // Hauteur de travail (mm), modifiable via le formulaire
        private double zTravailMm = 150.0;

        public Form1()
        {
            InitializeComponent();

            SDKSystem.Initialize();
            RefreshDeviceList();
            AfficherEnveloppe();
        }

        //======================================================================
        // ENVELOPPE : valeurs affichées dans le formulaire, modifiables à la main
        // puis appliquées au robot par le bouton "Appliquer".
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
        // MAPPAGE NORMALISÉ pixel -> enveloppe robot
        // Le centre des 4 coins détectés est normalisé (0..1) sur l'image puis
        // projeté linéairement dans la boîte d'enveloppe (marge de retrait de
        // 10 %). La cible est ainsi toujours dans l'enveloppe.
        //======================================================================
        private const double MARGE_ENVELOPPE = 0.10;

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

        //======================================================================
        // JOG AUTOMATIQUE : un incrément par tick vers la cible détectée
        // (lissée par moyenne glissante), sans mouvement sous HYSTERESIS_MM.
        //======================================================================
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

        private void timAuto_Tick(object sender, EventArgs e)
        {
            if (!chkAuto.Checked || !m_robot.Connecte || m_enCours)
                return;

            TraitementResult res;
            lock (resLock) { res = m_dernierResultat; }
            if (res == null || !res.Ok)
            {
                m_histCible.Clear();
                return;
            }

            m_enCours = true;
            try
            {
                double[] c = CibleLissee(res);

                try
                {
                    float[] pose = m_robot.LireXYZRPY();
                    double dMm = Math.Sqrt(
                        Math.Pow((c[0] / 1000.0 - pose[0]) * 1000.0, 2) +
                        Math.Pow((c[1] / 1000.0 - pose[1]) * 1000.0, 2) +
                        Math.Pow((c[2] / 1000.0 - pose[2]) * 1000.0, 2));
                    if (dMm < HYSTERESIS_MM) return;

                    if (chkOrientCam.Checked && res.DetrompeurTrouve)
                    {
                        // Orientation pilotée par la caméra : roll/pitch conservés,
                        // yaw corrigé de l'angle détrompeur (rotation autour de
                        // la normale du plan, proche de l'axe outil).
                        double yawCible = pose[5] + SIGNE_YAW_CAM * res.CorrectionAppliquee;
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
            catch { }
            finally { m_enCours = false; }
        }

        //======================================================================
        // ROBOT : connexion, approche, enveloppe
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
                // Activé dès la connexion : si aucun traitement n'est encore
                // disponible, le clic affichera le message adéquat.
                boutVersRobot.Enabled = m_robot.Connecte;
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

        // Le robot visite les 8 coins de la boîte par petits incréments : si un
        // coin est refusé, réduisez la boîte dans le formulaire.
        private void boutTestEnveloppe_Click(object sender, EventArgs e)
        {
            if (!m_robot.Connecte)
            {
                MessageBox.Show("Connectez d'abord le robot.");
                return;
            }
            try
            {
                var rapport = m_robot.TesterEnveloppe(20);
                MessageBox.Show("Rapport enveloppe :" + Environment.NewLine + string.Join(Environment.NewLine, rapport));
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erreur test enveloppe : " + ex.Message);
            }
        }

        private void boutVersRobot_Click(object sender, EventArgs e)
        {
            TraitementResult res;
            lock (resLock) { res = m_dernierResultat; }
            if (res == null || !res.Ok)
            {
                MessageBox.Show("Aucun résultat de traitement disponible.");
                return;
            }

            try
            {
                // 1. Cible lissée issue de la caméra (déjà dans l'enveloppe).
                double[] p = CibleLissee(res);
                double x = p[0], y = p[1], z = p[2];

                // 2. Approche en joints (repli : pose actuelle si non capturée).
                m_robot.AnnulerCollision();
                if (m_robot.JointsApproche == null)
                    m_robot.CapturerApproche();
                m_robot.AllerApproche();

                // 3. Pilotage incrémental, orientation actuelle conservée.
                bool atteint = m_robot.AllerVersIncrements(
                    x, y, z, 0, 0, 0, garderOrientation: true, maxPas: 12);

                if (!atteint)
                {
                    float[] poseLue = m_robot.LireXYZRPY();
                    MessageBox.Show(
                        m_robot.DerniereRaison + Environment.NewLine +
                        "Cible : " + x.ToString("F0") + ", " + y.ToString("F0") + ", " + z.ToString("F0") + " mm" + Environment.NewLine +
                        "Pose finale : " + string.Join(", ", poseLue.Select(v => v.ToString("F3"))) + Environment.NewLine +
                        "=> Ajustez l'enveloppe ou le Z travail dans le formulaire.");
                    return;
                }

                // 4. (option) prise ici : m_robot.OutilOn();

                MessageBox.Show(string.Format(
                    "Position atteinte : X={0:F1} Y={1:F1} Z={2:F1} mm", x, y, z));
            }
            catch (TraitementCarre.Echec ex)
            {
                MessageBox.Show("Traitement : " + ex.Message);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erreur robot : " + ex.Message);
            }
        }

        //======================================================================
        // ACQUISITION CAMÉRA (SDK MvCameraControl)
        //======================================================================
        private void RefreshDeviceList()
        {
            cbDeviceList.Items.Clear();
            int nRet = DeviceEnumerator.EnumDevices(enumTLayerType, out deviceInfoList);
            if (nRet != MvError.MV_OK)
            {
                MessageBox.Show("Enumerate devices fail!");
                return;
            }

            for (int i = 0; i < deviceInfoList.Count; i++)
            {
                IDeviceInfo deviceInfo = deviceInfoList[i];
                if (deviceInfo.UserDefinedName != "")
                    cbDeviceList.Items.Add(deviceInfo.TLayerType.ToString() + ": " + deviceInfo.UserDefinedName + " (" + deviceInfo.SerialNumber + ")");
                else
                    cbDeviceList.Items.Add(deviceInfo.TLayerType.ToString() + ": " + deviceInfo.ManufacturerName + " " + deviceInfo.ModelName + " (" + deviceInfo.SerialNumber + ")");
            }

            if (deviceInfoList.Count != 0)
                cbDeviceList.SelectedIndex = 0;
        }

        public void thAcquisition()
        {
            while (m_thActif)
            {
                while (!evtAcquisition.WaitOne()) ;

                while (m_acqImg)
                {
                    IFrameOut frameOut;
                    int nRet = device.StreamGrabber.GetImageBuffer(1000, out frameOut);
                    if (MvError.MV_OK == nRet)
                    {
                        try
                        {
                            device.ImageRender.DisplayOneFrame(m_hDisplay, frameOut.Image);

                            // Traitement 1 frame sur 10 (calcul lourd)
                            if (++m_compteurFrames % 10 == 0)
                                TraiterFrameAcquise(frameOut);
                        }
                        finally
                        {
                            device.StreamGrabber.FreeImageBuffer(frameOut);
                        }
                    }
                }
            }
        }

        private void boutInit_Click(object sender, EventArgs e)
        {
            if (deviceInfoList.Count == 0 || cbDeviceList.SelectedIndex == -1)
            {
                MessageBox.Show("No device, please select");
                return;
            }

            IDeviceInfo deviceInfo = deviceInfoList[cbDeviceList.SelectedIndex];

            try { device = DeviceFactory.CreateDevice(deviceInfo); }
            catch (Exception ex)
            {
                MessageBox.Show("Create Device fail!" + ex.Message);
                return;
            }

            int result = device.Open();
            if (result != MvError.MV_OK)
            {
                MessageBox.Show("Open Device fail!");
                return;
            }

            if (device is IGigEDevice)
            {
                IGigEDevice gigEDevice = device as IGigEDevice;

                int optionPacketSize;
                result = gigEDevice.GetOptimalPacketSize(out optionPacketSize);
                if (result != MvError.MV_OK)
                    MessageBox.Show("Warning: Get Packet Size failed!");
                else
                {
                    result = device.Parameters.SetIntValue("GevSCPSPacketSize", (long)optionPacketSize);
                    if (result != MvError.MV_OK)
                        MessageBox.Show("Warning: Set Packet Size failed!");
                }
            }

            device.Parameters.SetEnumValueByString("AcquisitionMode", "Continuous");
            device.Parameters.SetEnumValueByString("TriggerMode", "Off");

            this.cbDeviceList.BackColor = Color.LightGreen;

            m_hDisplay = pbImgAcq.Handle;

            acquisitionThread = new Thread(thAcquisition);
            acquisitionThread.Start();
        }

        private void boutAcq_Click(object sender, EventArgs e)
        {
            if (m_acqImg == true) return;
            m_acqImg = true;

            int result = device.StreamGrabber.StartGrabbing();
            if (result != MvError.MV_OK)
            {
                m_acqImg = false;
                m_thActif = false;
                evtAcquisition.Set();
                acquisitionThread.Join();
                MessageBox.Show("Start Grabbing Fail!");
                return;
            }

            evtAcquisition.Set();
        }

        private void boutStop_Click(object sender, EventArgs e)
        {
            if (m_acqImg == false) return;
            m_acqImg = false;

            int result = device.StreamGrabber.StopGrabbing();
            if (result != MvError.MV_OK)
                MessageBox.Show("Stop Grabbing Fail!");
        }

        private void boutLectParam_Click(object sender, EventArgs e)
        {
            IFloatValue floatValue;
            int result = device.Parameters.GetFloatValue("ExposureTime", out floatValue);
            if (result == MvError.MV_OK)
                tbTpsExpo.Text = floatValue.CurValue.ToString("F1");

            result = device.Parameters.GetFloatValue("Gain", out floatValue);
            if (result == MvError.MV_OK)
                tbGain.Text = floatValue.CurValue.ToString("F1");

            result = device.Parameters.GetFloatValue("ResultingFrameRate", out floatValue);
            if (result == MvError.MV_OK)
                tbFreqAcq.Text = floatValue.CurValue.ToString("F1");

            cbFormatPix.Items.Clear();
            IEnumValue enumValue;
            result = device.Parameters.GetEnumValue("PixelFormat", out enumValue);
            if (result == MvError.MV_OK)
            {
                foreach (var item in enumValue.SupportEnumEntries)
                {
                    cbFormatPix.Items.Add(item.Symbolic);
                    if (item.Symbolic == enumValue.CurEnumEntry.Symbolic)
                        cbFormatPix.SelectedIndex = cbFormatPix.Items.Count - 1;
                }
            }
        }

        private void boutEcritParam_Click(object sender, EventArgs e)
        {
            try
            {
                float.Parse(tbTpsExpo.Text);
                float.Parse(tbGain.Text);
                float.Parse(tbFreqAcq.Text);
            }
            catch
            {
                MessageBox.Show("Please enter correct type!");
                return;
            }

            device.Parameters.SetEnumValue("ExposureAuto", 0);
            int result = device.Parameters.SetFloatValue("ExposureTime", float.Parse(tbTpsExpo.Text));
            if (result != MvError.MV_OK) MessageBox.Show("Set Exposure Time Fail!");

            device.Parameters.SetEnumValue("GainAuto", 0);
            result = device.Parameters.SetFloatValue("Gain", float.Parse(tbGain.Text));
            if (result != MvError.MV_OK) MessageBox.Show("Set Gain Fail!");

            result = device.Parameters.SetBoolValue("AcquisitionFrameRateEnable", true);
            if (result != MvError.MV_OK) MessageBox.Show("Set AcquisitionFrameRateEnable Fail!");
            else
            {
                result = device.Parameters.SetFloatValue("AcquisitionFrameRate", float.Parse(tbFreqAcq.Text));
                if (result != MvError.MV_OK) MessageBox.Show("Set Frame Rate Fail!");
            }
        }

        private void boutQuit_Click(object sender, EventArgs e)
        {
            if (m_acqImg == true)
                boutStop_Click(sender, e);

            m_thActif = false;
            if (acquisitionThread != null)
            {
                evtAcquisition.Set();
                acquisitionThread.Join();
            }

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

        //======================================================================
        // TRAITEMENT : stocke le résultat (pour le robot) + affichage annoté
        //======================================================================
        private void TraiterFrameAcquise(IFrameOut frame)
        {
            try
            {
                using (var bmp = FrameVersBitmap(frame.Image))
                {
                    if (bmp == null) return;

                    TraitementResult res = TraitementCarre.Traiter(bmp);

                    lock (resLock) { m_dernierResultat = res; }

                    // Image annotée créée tant que bmp est encore vivant
                    Bitmap vue = DessinerResultat(bmp, res);

                    this.BeginInvoke(new Action(() =>
                    {
                        var ancienne = pbResultat.Image;
                        pbResultat.Image = vue;
                        ancienne?.Dispose();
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
                    }));
                }
            }
            catch (TraitementCarre.Echec) { }
            catch (Exception ex) { Console.WriteLine(ex.Message); }
        }

        //======================================================================
        // Conversion frame SDK -> Bitmap 24 bits (Mono8, via PixelDataPtr)
        //======================================================================
        private static Bitmap FrameVersBitmap(IImage img)
        {
            int w = (int)img.Width, h = (int)img.Height;

            int nbPixels = w * h;
            if (nbPixels <= 0 || img.PixelDataPtr == IntPtr.Zero) return null;

            byte[] data = new byte[nbPixels];
            Marshal.Copy(img.PixelDataPtr, data, 0, nbPixels);

            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            var bmd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, bmp.PixelFormat);
            unsafe
            {
                byte* dst = (byte*)bmd.Scan0;
                for (int y = 0; y < h; y++)
                {
                    byte* ligne = dst + y * bmd.Stride;
                    int srcY = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        byte g = data[srcY + x];
                        byte* d = ligne + 3 * x;
                        d[0] = d[1] = d[2] = g;
                    }
                }
            }
            bmp.UnlockBits(bmd);
            return bmp;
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
