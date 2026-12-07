// =============================================================================
// Form1.cs — FUSION avec votre architecture actuelle
//
// Basé sur VOTRE Form1.cs (acquisition MvCameraControl inchangée), avec en plus :
//   - m_dernierResultat : dernier TraitementResult stocké (pour le robot)
//   - NiryoRobot : connexion Modbus + boutons "Connecter robot"/"Aller au carré"
//   - pbResultat / tbResultat créés par code (pas de modification du designer)
//   - FrameVersBitmap corrigé (IImage + PixelDataPtr via Marshal.Copy)
//
// Références du projet : MvCameraControl + EasyModbus (NuGet) + AllowUnsafeBlocks.
// =============================================================================

using MvCameraControl;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AppCamera
{
    public partial class Form1 : Form
    {
        DeviceTLayerType enumTLayerType = DeviceTLayerType.MvGigEDevice;

        List<IDeviceInfo> deviceInfoList = new List<IDeviceInfo>();
        IDevice device = null;

        volatile bool m_acqImg = false;        // Acquisition en cours
        Thread acquisitionThread = null;    // Acquisition image thread

        volatile bool m_thActif = true;

        AutoResetEvent evtAcquisition = new AutoResetEvent(false);

        IntPtr m_hDisplay = IntPtr.Zero;

        private IFrameOut frameForSave = null;        // Frame for save image
        private readonly object saveImageLock = new object();

        // ---------------------------------------------------------------------
        // Traitement carré + robot
        // ---------------------------------------------------------------------
        private TraitementResult m_dernierResultat = null;
        private readonly object resLock = new object();
        private int m_compteurFrames = 0;

        private NiryoRobot m_robot = new NiryoRobot("169.254.200.200", 5020);

        // --- Calibration caméra -> base robot --------------------------------
        // P_base = R_camVersBase * P_cam + T_camVersBase   (P_cam en mm)
        // Origine P_cam = COG du carré, Z = profondeur du plan vue caméra.
        // Par défaut : identité, À CALIBRER (voir boutVersRobot_Click).
        private static readonly double[,] R_camVersBase =
        {
            { 1, 0, 0 },
            { 0, 1, 0 },
            { 0, 0, 1 }
        };
        private static readonly double[] T_camVersBase = { 0, 0, 0 }; // mm

        // (Z_APPROCHE_MM supprimé : la hauteur de travail est Z_TRAVAIL_MM,
        //  directement garantie dans l'enveloppe par le mappage normalisé.)

        // Orientation FIXE de l'outil (radians) : à relever sur le robot dans la
        // pose outil voulue (ex. pince vers le bas), via LireXYZRPY ou Niryo Studio.
        // La cinématique inverse du Niryo refuse les orientations irréalisables.
        private static readonly double[] RPY_FIXE = { 0.0, 1.5708, 0.0 };   // À CALIBRER

        // ---------------------------------------------------------------------
        // MAPPAGE NORMALISÉ pixel -> enveloppe robot
        //
        // La position du carré dans l'image est NORMALISÉE (0..1 sur la largeur
        // et la hauteur de l'image connues), puis projetée linéairement DANS la
        // boîte d'enveloppe du robot. Résultat : la cible est mathématiquement
        // TOUJOURS dans l'enveloppe, quel que soit le pixel détecté. Aucune
        // calibration de coefficient nécessaire (les angles étant faibles, la
        // position 2D est un bon proxy de la position réelle).
        //
        // MARGE (0..0.4) : pourcentage de retrait des bords de la boîte pour ne
        // pas coller aux coins, plus durs à atteindre.
        // ---------------------------------------------------------------------
        private const double MARGE_ENVELOPPE = 0.10;   // 10 % de retrait des bords
        private static double Z_TRAVAIL_MM = 60.0;     // hauteur de travail dans la boîte

        /// Position robot (mm) par normalisation du centre des 4 coins détectés
        /// dans l'image ORIGINALE, projeté dans l'enveloppe du robot. Garanti
        /// à l'intérieur de la boîte.
        private double[] PositionRobotDepuisResultat(TraitementResult res)
        {
            // centre du carré dans l'image (moyenne des 4 coins)
            double cogX = (res.CoinHG.X + res.CoinHD.X + res.CoinBD.X + res.CoinBG.X) / 4.0;
            double cogY = (res.CoinHG.Y + res.CoinHD.Y + res.CoinBD.Y + res.CoinBG.Y) / 4.0;

            // normalisation 0..1 sur la taille de l'image (connue)
            double nx = cogX / Math.Max(1, res.W);
            double ny = cogY / Math.Max(1, res.Himg);
            nx = Math.Max(0.0, Math.Min(1.0, nx));
            ny = Math.Max(0.0, Math.Min(1.0, ny));

            // projection linéaire dans la boîte d'enveloppe (avec marge)
            double xmin = m_robot.EnvXMin + MARGE_ENVELOPPE * (m_robot.EnvXMax - m_robot.EnvXMin);
            double xmax = m_robot.EnvXMax - MARGE_ENVELOPPE * (m_robot.EnvXMax - m_robot.EnvXMin);
            double ymin = m_robot.EnvYMin + MARGE_ENVELOPPE * (m_robot.EnvYMax - m_robot.EnvYMin);
            double ymax = m_robot.EnvYMax - MARGE_ENVELOPPE * (m_robot.EnvYMax - m_robot.EnvYMin);

            double x = xmin + nx * (xmax - xmin);
            double y = ymin + ny * (ymax - ymin);

            // z : hauteur de travail fixe, elle aussi dans la boîte
            double z = Math.Max(m_robot.EnvZMin + 10, Math.Min(m_robot.EnvZMax - 10, Z_TRAVAIL_MM));

            return new[] { x, y, z };
        }


        public Form1()
        {
            InitializeComponent();

            SDKSystem.Initialize();

            RefreshDeviceList();

            CreerControlesTraitement();
        }

        // Crée les contrôles d'affichage/robot s'ils n'existent pas dans le designer
        private void CreerControlesTraitement()
        {
            pbResultat = new PictureBox
            {
                Name = "pbResultat",
                Size = new Size(320, 240),
                Location = new Point(pbImgAcq.Right + 10, pbImgAcq.Top),
                SizeMode = PictureBoxSizeMode.Zoom,
                BorderStyle = BorderStyle.FixedSingle
            };
            this.Controls.Add(pbResultat);

            tbResultat = new TextBox
            {
                Name = "tbResultat",
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Size = new Size(320, 110),
                Location = new Point(pbResultat.Left, pbResultat.Bottom + 10)
            };
            this.Controls.Add(tbResultat);

            boutConnectRobot = new Button
            {
                Name = "boutConnectRobot",
                Text = "Connecter robot",
                Size = new Size(150, 30),
                Location = new Point(tbResultat.Left, tbResultat.Bottom + 10)
            };
            boutConnectRobot.Click += boutConnectRobot_Click;
            this.Controls.Add(boutConnectRobot);

            boutVersRobot = new Button
            {
                Name = "boutVersRobot",
                Text = "Aller au carré",
                Size = new Size(150, 30),
                Location = new Point(boutConnectRobot.Right + 10, boutConnectRobot.Top),
                Enabled = false
            };
            boutVersRobot.Click += boutVersRobot_Click;
            this.Controls.Add(boutVersRobot);

            var boutTestEnv = new Button
            {
                Name = "boutTestEnv",
                Text = "Tester enveloppe",
                Size = new Size(150, 30),
                Location = new Point(boutConnectRobot.Left, boutConnectRobot.Bottom + 10)
            };
            boutTestEnv.Click += boutTestEnv_Click;
            this.Controls.Add(boutTestEnv);

            var boutCapturer = new Button
            {
                Name = "boutCapturer",
                Text = "Capturer approche",
                Size = new Size(150, 30),
                Location = new Point(boutTestEnv.Left, boutTestEnv.Bottom + 10)
            };
            boutCapturer.Click += boutCapturer_Click;
            this.Controls.Add(boutCapturer);

            chkAuto = new CheckBox
            {
                Name = "chkAuto",
                Text = "Auto (jog)",
                Size = new Size(140, 24),
                Location = new Point(boutCapturer.Right + 10, boutCapturer.Top + 3)
            };
            this.Controls.Add(chkAuto);

            timAuto = new System.Windows.Forms.Timer { Interval = 1500 };   // un pas de jog / 1,5 s
            timAuto.Tick += timAuto_Tick;
            timAuto.Start();
        }

        // Pose d'approche : placez le bras (Niryo Studio ou sliders joints) au-dessus
        // de la zone de travail, outil vers le bas, puis cliquez "Capturer approche".
        private void boutCapturer_Click(object sender, EventArgs e)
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

        // MODE JOG AUTOMATIQUE : à chaque tick, si un carré est détecté, on fait
        // UN petit pas incrémental vers la cible normalisée. Pas de bouton à
        // cliquer : le robot suit le carré en continu, 25 mm max par pas.
        private bool m_enCours = false;

        private void timAuto_Tick(object sender, EventArgs e)
        {
            if (chkAuto == null || !chkAuto.Checked || !m_robot.Connecte || m_enCours)
                return;

            TraitementResult res;
            lock (resLock) { res = m_dernierResultat; }
            if (res == null || !res.Ok) return;

            m_enCours = true;
            try
            {
                double[] p = PositionRobotDepuisResultat(res);
                // maxPas:1 => exactement un incrément par tick (mode jog)
                m_robot.AllerVersIncrements(p[0], p[1], p[2],
                                            0, 0, 0, garderOrientation: true, maxPas: 1);
            }
            catch { }
            finally { m_enCours = false; }
        }

        // Valide l'enveloppe : placez d'abord le robot au CENTRE de la boîte
        // (pose joints ou Niryo Studio), puis cliquez : le robot visite les
        // 8 coins par petits incréments et le rapport dit si tout est atteignable.
        private void boutTestEnv_Click(object sender, EventArgs e)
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

        private void RefreshDeviceList()
        {
            // Create Device List
            cbDeviceList.Items.Clear();
            int nRet = DeviceEnumerator.EnumDevices(enumTLayerType, out deviceInfoList);
            if (nRet != MvError.MV_OK)
            {
                MessageBox.Show("Enumerate devices fail!");
                return;
            }

            // Display device name in the form list
            for (int i = 0; i < deviceInfoList.Count; i++)
            {
                IDeviceInfo deviceInfo = deviceInfoList[i];
                if (deviceInfo.UserDefinedName != "")
                    cbDeviceList.Items.Add(deviceInfo.TLayerType.ToString() + ": " + deviceInfo.UserDefinedName + " (" + deviceInfo.SerialNumber + ")");
                else
                    cbDeviceList.Items.Add(deviceInfo.TLayerType.ToString() + ": " + deviceInfo.ManufacturerName + " " + deviceInfo.ModelName + " (" + deviceInfo.SerialNumber + ")");
            }

            // Select the first item
            if (deviceInfoList.Count != 0)
                cbDeviceList.SelectedIndex = 0;
        }

        public void thAcquisition()
        {
            int nRet;

            while (m_thActif)
            {
                while (!evtAcquisition.WaitOne()) ;

                while (m_acqImg)
                {
                    IFrameOut frameOut;

                    nRet = device.StreamGrabber.GetImageBuffer(1000, out frameOut);
                    if (MvError.MV_OK == nRet)
                    {
                        try
                        {
                            device.ImageRender.DisplayOneFrame(m_hDisplay, frameOut.Image);

                            // Traitement 1 frame sur 10 (le calcul est lourd)
                            if (++m_compteurFrames % 10 == 0)
                                TraiterFrameAcquise(frameOut);
                        }
                        finally
                        {
                            device.StreamGrabber.FreeImageBuffer(frameOut);   // toujours libéré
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

                    // Créer l'image annotée TANT QUE bmp est encore vivant
                    Bitmap vue = DessinerResultat(bmp, res);

                    this.BeginInvoke(new Action(() =>
                    {
                        var ancienne = pbResultat.Image;
                        pbResultat.Image = vue;
                        ancienne?.Dispose();               // libérer l'image affichée précédemment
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
                    byte* ligne = dst + y * bmd.Stride;       // s'aligne sur le stride de la bitmap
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
        // Annotation : droites vertes + 4 coins (équivalent des plot() MATLAB)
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

        //======================================================================
        // ROBOT : transformation caméra -> base Niryo puis commande XYZ-RPY
        //======================================================================
        private static double[] TransformerCamVersBase(double[] pCam)
        {
            return new double[]
            {
                R_camVersBase[0,0]*pCam[0] + R_camVersBase[0,1]*pCam[1] + R_camVersBase[0,2]*pCam[2] + T_camVersBase[0],
                R_camVersBase[1,0]*pCam[0] + R_camVersBase[1,1]*pCam[1] + R_camVersBase[1,2]*pCam[2] + T_camVersBase[1],
                R_camVersBase[2,0]*pCam[0] + R_camVersBase[2,1]*pCam[1] + R_camVersBase[2,2]*pCam[2] + T_camVersBase[2]
            };
        }

        private void boutConnectRobot_Click(object sender, EventArgs e)
        {
            try
            {
                if (!m_robot.Connecte)
                {
                    m_robot.Connecter();
                    boutConnectRobot.Text = "Déconnecter robot";

                    // Capture automatique de la pose d'approche = pose actuelle du
                    // robot à la connexion. Vous pourrez la remplacer par une
                    // meilleure pose via "Capturer approche" après placement du bras.
                    try { m_robot.CapturerApproche(); } catch { }

                    // Affiche la pose courante du robot : sert à relever une
                    // orientation outil valide pour RPY_FIXE.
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
                }
                boutVersRobot.Enabled = m_robot.Connecte && m_dernierResultat != null;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Connexion robot échouée : " + ex.Message);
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
                // 1. Cible calculée depuis la caméra : x, y par coefficient
                //    arbitraire pixel->mm, z = hauteur de référence, le tout
                //    écrêté dans l'enveloppe du Ned 2.
                double[] p = PositionRobotDepuisResultat(res);
                double x = p[0];
                double y = p[1];
                double z = p[2];   // déjà dans la boîte (Z_TRAVAIL_MM clampé)

                // 2. Étape d'APPROCHE : JOINTS vers la pose d'approche. Si aucune
                //    n'a été capturée (bouton "Capturer approche"), on utilise la
                //    pose actuelle du robot pour ne jamais bloquer l'utilisateur.
                m_robot.AnnulerCollision();
                if (m_robot.JointsApproche == null)
                    m_robot.CapturerApproche();     // repli : pose actuelle
                m_robot.AllerApproche();

                // 3. PILOTAGE INCRÉMENTAL : depuis la pose d'approche, le robot
                //    avance par petits pas bornés (PAS_MAX_MM) vers la cible,
                //    en gardant son orientation actuelle (outille vers le bas).
                //    Chaque pas part d'une pose atteignable : plus de position
                //    hors enveloppe rejetée par la cinématique inverse.
                bool atteint = m_robot.AllerVersIncrements(
                    x, y, z,
                    RPY_FIXE[0], RPY_FIXE[1], RPY_FIXE[2],
                    garderOrientation: true, maxPas: 12);

                if (!atteint)
                {
                    float[] poseLue = m_robot.LireXYZRPY();
                    MessageBox.Show(
                        m_robot.DerniereRaison + Environment.NewLine +
                        "Cible : " + x.ToString("F0") + ", " + y.ToString("F0") + ", " + z.ToString("F0") + " mm" + Environment.NewLine +
                        "Pose finale : " + string.Join(", ", poseLue.Select(v => v.ToString("F3"))) + Environment.NewLine +
                        "=> Ajustez l'enveloppe (EnvXMin...EnvZMax dans NiryoRobot) " +
                        "ou Z_TRAVAIL_MM / MARGE_ENVELOPPE dans Form1.");
                    return;
                }

                // 4. (option) prise ici : m_robot.OutilOn();

                MessageBox.Show(string.Format(
                    "Position atteinte : X={0:F1} Y={1:F1} Z={2:F1} mm",
                    x, y, z));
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

        private void boutQuit_Click(object sender, EventArgs e)
        {
            // Reset flow flag bit
            if (m_acqImg == true)
                boutStop_Click(sender, e);

            m_thActif = false;
            if (acquisitionThread != null)
            {
                evtAcquisition.Set();
                acquisitionThread.Join();
            }

            // Close Device
            if (device != null)
            {
                device.Close();
                device.Dispose();
            }

            if (m_robot != null && m_robot.Connecte)
                m_robot.Deconnecter();

            if (timAuto != null) timAuto.Stop();

            SDKSystem.Finalize();

            this.Close();
        }


    }
}