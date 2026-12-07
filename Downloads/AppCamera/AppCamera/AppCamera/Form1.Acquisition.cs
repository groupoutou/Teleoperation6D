// =============================================================================
// Form1.Acquisition.cs — acquisition caméra Hikrobot via le SDK
// MvCameraControl. Une frame sur 10 est convertie en Bitmap puis déposée dans
// la file de traitement (convertir sur le thread d'acquisition est rapide ;
// le calcul lourd reste dans le worker de Form1.Traitement.cs).
// =============================================================================

using MvCameraControl;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AppCamera
{
    public partial class Form1 : Form
    {
        // --- SDK + thread d'acquisition ---------------------------------------
        private readonly DeviceTLayerType enumTLayerType = DeviceTLayerType.MvGigEDevice;
        private List<IDeviceInfo> deviceInfoList = new List<IDeviceInfo>();
        private IDevice device = null;
        private Thread acquisitionThread = null;
        private volatile bool m_acqImg = false;
        private volatile bool m_thActif = true;
        private readonly AutoResetEvent evtAcquisition = new AutoResetEvent(false);
        private IntPtr m_hDisplay = IntPtr.Zero;
        private int m_compteurFrames = 0;

        //======================================================================
        // ÉNUMÉRATION DES CAMÉRAS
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

        //======================================================================
        // BOUCLE D'ACQUISITION : affichage + dépôt d'une frame sur 10 dans la
        // file de traitement (FreeImageBuffer toujours exécuté)
        //======================================================================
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
                            {
                                Bitmap bmp = FrameVersBitmap(frameOut.Image);
                                if (bmp != null && !m_fileTraitement.TryAdd(bmp))
                                    bmp.Dispose();   // file pleine : frame suivante
                            }
                        }
                        finally
                        {
                            device.StreamGrabber.FreeImageBuffer(frameOut);
                        }
                    }
                }
            }
        }

        //======================================================================
        // INITIALISATION / DÉMARRAGE / ARRÊT DU FLUX
        //======================================================================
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

        //======================================================================
        // LECTURE / ÉCRITURE DES PARAMÈTRES CAMÉRA
        //======================================================================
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
        // CONVERSION frame SDK -> Bitmap 24 bits (Mono8, via PixelDataPtr)
        // NB : img.PixelData est vide (ImageSize=0), il faut copier depuis
        // PixelDataPtr via Marshal.Copy.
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
    }
}
