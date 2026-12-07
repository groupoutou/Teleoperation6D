namespace AppCamera
{
    partial class Form1
    {
        /// <summary>
        /// Variable nécessaire au concepteur.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Nettoyage des ressources utilisées.
        /// </summary>
        /// <param name="disposing">true si les ressources managées doivent être supprimées ; sinon, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Code généré par le Concepteur Windows Form

        /// <summary>
        /// Méthode requise pour la prise en charge du concepteur - ne modifiez pas
        /// le contenu de cette méthode avec l'éditeur de code.
        /// </summary>
        private void InitializeComponent()
        {
            this.components = new System.ComponentModel.Container();
            this.pbImgAcq = new System.Windows.Forms.PictureBox();
            this.boutInit = new System.Windows.Forms.Button();
            this.boutAcq = new System.Windows.Forms.Button();
            this.boutStop = new System.Windows.Forms.Button();
            this.boutQuit = new System.Windows.Forms.Button();
            this.cbDeviceList = new System.Windows.Forms.ComboBox();
            this.gbParametre = new System.Windows.Forms.GroupBox();
            this.boutEcritParam = new System.Windows.Forms.Button();
            this.boutLectParam = new System.Windows.Forms.Button();
            this.cbFormatPix = new System.Windows.Forms.ComboBox();
            this.tbFreqAcq = new System.Windows.Forms.TextBox();
            this.tbGain = new System.Windows.Forms.TextBox();
            this.tbTpsExpo = new System.Windows.Forms.TextBox();
            this.lblFormatPix = new System.Windows.Forms.Label();
            this.lblFreqAcq = new System.Windows.Forms.Label();
            this.lblTpsExpo = new System.Windows.Forms.Label();
            this.lblGain = new System.Windows.Forms.Label();
            this.tbResultat = new System.Windows.Forms.TextBox();
            this.boutConnectRobot = new System.Windows.Forms.Button();
            this.boutVersRobot = new System.Windows.Forms.Button();
            this.chkAuto = new System.Windows.Forms.CheckBox();
            this.timAuto = new System.Windows.Forms.Timer(this.components);
            this.pbResultat = new System.Windows.Forms.PictureBox();
            this.boutCapturerApproche = new System.Windows.Forms.Button();
            this.boutTestEnveloppe = new System.Windows.Forms.Button();
            this.chkOrientCam = new System.Windows.Forms.CheckBox();
            this.gbEnveloppe = new System.Windows.Forms.GroupBox();
            this.lblEnvXMin = new System.Windows.Forms.Label();
            this.lblEnvXMax = new System.Windows.Forms.Label();
            this.lblEnvYMin = new System.Windows.Forms.Label();
            this.lblEnvYMax = new System.Windows.Forms.Label();
            this.lblEnvZMin = new System.Windows.Forms.Label();
            this.lblEnvZMax = new System.Windows.Forms.Label();
            this.lblZTravail = new System.Windows.Forms.Label();
            this.tbEnvXMin = new System.Windows.Forms.TextBox();
            this.tbEnvXMax = new System.Windows.Forms.TextBox();
            this.tbEnvYMin = new System.Windows.Forms.TextBox();
            this.tbEnvYMax = new System.Windows.Forms.TextBox();
            this.tbEnvZMin = new System.Windows.Forms.TextBox();
            this.tbEnvZMax = new System.Windows.Forms.TextBox();
            this.tbZTravail = new System.Windows.Forms.TextBox();
            this.boutAppliquerEnv = new System.Windows.Forms.Button();
            ((System.ComponentModel.ISupportInitialize)(this.pbImgAcq)).BeginInit();
            this.gbParametre.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.pbResultat)).BeginInit();
            this.gbEnveloppe.SuspendLayout();
            this.SuspendLayout();
            // 
            // pbImgAcq
            // 
            this.pbImgAcq.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.pbImgAcq.Location = new System.Drawing.Point(18, 80);
            this.pbImgAcq.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.pbImgAcq.Name = "pbImgAcq";
            this.pbImgAcq.Size = new System.Drawing.Size(587, 593);
            this.pbImgAcq.SizeMode = System.Windows.Forms.PictureBoxSizeMode.StretchImage;
            this.pbImgAcq.TabIndex = 0;
            this.pbImgAcq.TabStop = false;
            // 
            // boutInit
            // 
            this.boutInit.Location = new System.Drawing.Point(783, 66);
            this.boutInit.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.boutInit.Name = "boutInit";
            this.boutInit.Size = new System.Drawing.Size(112, 35);
            this.boutInit.TabIndex = 1;
            this.boutInit.Text = "Initialisation";
            this.boutInit.UseVisualStyleBackColor = true;
            this.boutInit.Click += new System.EventHandler(this.boutInit_Click);
            // 
            // boutAcq
            // 
            this.boutAcq.Location = new System.Drawing.Point(729, 529);
            this.boutAcq.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.boutAcq.Name = "boutAcq";
            this.boutAcq.Size = new System.Drawing.Size(112, 35);
            this.boutAcq.TabIndex = 2;
            this.boutAcq.Text = "Acquisition";
            this.boutAcq.UseVisualStyleBackColor = true;
            this.boutAcq.Click += new System.EventHandler(this.boutAcq_Click);
            // 
            // boutStop
            // 
            this.boutStop.Location = new System.Drawing.Point(940, 529);
            this.boutStop.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.boutStop.Name = "boutStop";
            this.boutStop.Size = new System.Drawing.Size(112, 35);
            this.boutStop.TabIndex = 3;
            this.boutStop.Text = "Arrêt";
            this.boutStop.UseVisualStyleBackColor = true;
            this.boutStop.Click += new System.EventHandler(this.boutStop_Click);
            // 
            // boutQuit
            // 
            this.boutQuit.Location = new System.Drawing.Point(906, 638);
            this.boutQuit.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.boutQuit.Name = "boutQuit";
            this.boutQuit.Size = new System.Drawing.Size(112, 35);
            this.boutQuit.TabIndex = 4;
            this.boutQuit.Text = "Fermeture";
            this.boutQuit.UseVisualStyleBackColor = true;
            this.boutQuit.Click += new System.EventHandler(this.boutQuit_Click);
            // 
            // cbDeviceList
            // 
            this.cbDeviceList.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(255)))), ((int)(((byte)(128)))), ((int)(((byte)(0)))));
            this.cbDeviceList.FormattingEnabled = true;
            this.cbDeviceList.Location = new System.Drawing.Point(18, 18);
            this.cbDeviceList.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.cbDeviceList.Name = "cbDeviceList";
            this.cbDeviceList.Size = new System.Drawing.Size(586, 28);
            this.cbDeviceList.TabIndex = 5;
            // 
            // gbParametre
            // 
            this.gbParametre.Controls.Add(this.boutEcritParam);
            this.gbParametre.Controls.Add(this.boutLectParam);
            this.gbParametre.Controls.Add(this.cbFormatPix);
            this.gbParametre.Controls.Add(this.tbFreqAcq);
            this.gbParametre.Controls.Add(this.tbGain);
            this.gbParametre.Controls.Add(this.tbTpsExpo);
            this.gbParametre.Controls.Add(this.lblFormatPix);
            this.gbParametre.Controls.Add(this.lblFreqAcq);
            this.gbParametre.Controls.Add(this.lblTpsExpo);
            this.gbParametre.Controls.Add(this.lblGain);
            this.gbParametre.Location = new System.Drawing.Point(687, 129);
            this.gbParametre.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.gbParametre.Name = "gbParametre";
            this.gbParametre.Padding = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.gbParametre.Size = new System.Drawing.Size(432, 308);
            this.gbParametre.TabIndex = 6;
            this.gbParametre.TabStop = false;
            this.gbParametre.Text = "Parametres";
            // 
            // boutEcritParam
            // 
            this.boutEcritParam.Location = new System.Drawing.Point(254, 245);
            this.boutEcritParam.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.boutEcritParam.Name = "boutEcritParam";
            this.boutEcritParam.Size = new System.Drawing.Size(112, 35);
            this.boutEcritParam.TabIndex = 9;
            this.boutEcritParam.Text = "Ecriture";
            this.boutEcritParam.UseVisualStyleBackColor = true;
            this.boutEcritParam.Click += new System.EventHandler(this.boutEcritParam_Click);
            // 
            // boutLectParam
            // 
            this.boutLectParam.Location = new System.Drawing.Point(42, 245);
            this.boutLectParam.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.boutLectParam.Name = "boutLectParam";
            this.boutLectParam.Size = new System.Drawing.Size(112, 35);
            this.boutLectParam.TabIndex = 8;
            this.boutLectParam.Text = "Lecture";
            this.boutLectParam.UseVisualStyleBackColor = true;
            this.boutLectParam.Click += new System.EventHandler(this.boutLectParam_Click);
            // 
            // cbFormatPix
            // 
            this.cbFormatPix.FormattingEnabled = true;
            this.cbFormatPix.Location = new System.Drawing.Point(219, 197);
            this.cbFormatPix.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.cbFormatPix.Name = "cbFormatPix";
            this.cbFormatPix.Size = new System.Drawing.Size(180, 28);
            this.cbFormatPix.TabIndex = 7;
            // 
            // tbFreqAcq
            // 
            this.tbFreqAcq.Location = new System.Drawing.Point(219, 146);
            this.tbFreqAcq.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.tbFreqAcq.Name = "tbFreqAcq";
            this.tbFreqAcq.Size = new System.Drawing.Size(148, 26);
            this.tbFreqAcq.TabIndex = 6;
            // 
            // tbGain
            // 
            this.tbGain.Location = new System.Drawing.Point(216, 94);
            this.tbGain.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.tbGain.Name = "tbGain";
            this.tbGain.Size = new System.Drawing.Size(148, 26);
            this.tbGain.TabIndex = 5;
            // 
            // tbTpsExpo
            // 
            this.tbTpsExpo.Location = new System.Drawing.Point(216, 37);
            this.tbTpsExpo.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.tbTpsExpo.Name = "tbTpsExpo";
            this.tbTpsExpo.Size = new System.Drawing.Size(148, 26);
            this.tbTpsExpo.TabIndex = 4;
            // 
            // lblFormatPix
            // 
            this.lblFormatPix.AutoSize = true;
            this.lblFormatPix.Location = new System.Drawing.Point(38, 197);
            this.lblFormatPix.Margin = new System.Windows.Forms.Padding(4, 0, 4, 0);
            this.lblFormatPix.Name = "lblFormatPix";
            this.lblFormatPix.Size = new System.Drawing.Size(103, 20);
            this.lblFormatPix.TabIndex = 3;
            this.lblFormatPix.Text = "Format pixel :";
            // 
            // lblFreqAcq
            // 
            this.lblFreqAcq.AutoSize = true;
            this.lblFreqAcq.Location = new System.Drawing.Point(38, 151);
            this.lblFreqAcq.Margin = new System.Windows.Forms.Padding(4, 0, 4, 0);
            this.lblFreqAcq.Name = "lblFreqAcq";
            this.lblFreqAcq.Size = new System.Drawing.Size(124, 20);
            this.lblFreqAcq.TabIndex = 2;
            this.lblFreqAcq.Text = "Frequence acq :";
            // 
            // lblTpsExpo
            // 
            this.lblTpsExpo.AutoSize = true;
            this.lblTpsExpo.Location = new System.Drawing.Point(38, 42);
            this.lblTpsExpo.Margin = new System.Windows.Forms.Padding(4, 0, 4, 0);
            this.lblTpsExpo.Name = "lblTpsExpo";
            this.lblTpsExpo.Size = new System.Drawing.Size(81, 20);
            this.lblTpsExpo.TabIndex = 1;
            this.lblTpsExpo.Text = "Tps expo :";
            // 
            // lblGain
            // 
            this.lblGain.AutoSize = true;
            this.lblGain.Location = new System.Drawing.Point(38, 98);
            this.lblGain.Margin = new System.Windows.Forms.Padding(4, 0, 4, 0);
            this.lblGain.Name = "lblGain";
            this.lblGain.Size = new System.Drawing.Size(55, 20);
            this.lblGain.TabIndex = 0;
            this.lblGain.Text = "Gain : ";
            // 
            // tbResultat
            // 
            this.tbResultat.Location = new System.Drawing.Point(1197, 550);
            this.tbResultat.Multiline = true;
            this.tbResultat.Name = "tbResultat";
            this.tbResultat.ReadOnly = true;
            this.tbResultat.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.tbResultat.Size = new System.Drawing.Size(395, 180);
            this.tbResultat.TabIndex = 7;
            // 
            // gbEnveloppe
            // 
            this.gbEnveloppe.Controls.Add(this.lblEnvXMin);
            this.gbEnveloppe.Controls.Add(this.lblEnvXMax);
            this.gbEnveloppe.Controls.Add(this.lblEnvYMin);
            this.gbEnveloppe.Controls.Add(this.lblEnvYMax);
            this.gbEnveloppe.Controls.Add(this.lblEnvZMin);
            this.gbEnveloppe.Controls.Add(this.lblEnvZMax);
            this.gbEnveloppe.Controls.Add(this.lblZTravail);
            this.gbEnveloppe.Controls.Add(this.tbEnvXMin);
            this.gbEnveloppe.Controls.Add(this.tbEnvXMax);
            this.gbEnveloppe.Controls.Add(this.tbEnvYMin);
            this.gbEnveloppe.Controls.Add(this.tbEnvYMax);
            this.gbEnveloppe.Controls.Add(this.tbEnvZMin);
            this.gbEnveloppe.Controls.Add(this.tbEnvZMax);
            this.gbEnveloppe.Controls.Add(this.tbZTravail);
            this.gbEnveloppe.Controls.Add(this.boutAppliquerEnv);
            this.gbEnveloppe.Location = new System.Drawing.Point(687, 700);
            this.gbEnveloppe.Name = "gbEnveloppe";
            this.gbEnveloppe.Size = new System.Drawing.Size(432, 240);
            this.gbEnveloppe.TabIndex = 15;
            this.gbEnveloppe.TabStop = false;
            this.gbEnveloppe.Text = "Enveloppe robot (mm)";
            // 
            // boutConnectRobot
            // 
            this.boutConnectRobot.Location = new System.Drawing.Point(1197, 53);
            this.boutConnectRobot.Name = "boutConnectRobot";
            this.boutConnectRobot.Size = new System.Drawing.Size(195, 61);
            this.boutConnectRobot.TabIndex = 8;
            this.boutConnectRobot.Text = "Connecter robot";
            this.boutConnectRobot.UseVisualStyleBackColor = true;
            this.boutConnectRobot.Click += new System.EventHandler(this.boutConnectRobot_Click);
            // 
            // boutVersRobot
            // 
            this.boutVersRobot.Enabled = false;
            this.boutVersRobot.Location = new System.Drawing.Point(1420, 53);
            this.boutVersRobot.Name = "boutVersRobot";
            this.boutVersRobot.Size = new System.Drawing.Size(192, 78);
            this.boutVersRobot.TabIndex = 9;
            this.boutVersRobot.Text = "Aller au carré";
            this.boutVersRobot.UseVisualStyleBackColor = true;
            this.boutVersRobot.Click += new System.EventHandler(this.boutVersRobot_Click);
            // 
            // boutCapturerApproche
            // 
            this.boutCapturerApproche.Location = new System.Drawing.Point(687, 470);
            this.boutCapturerApproche.Name = "boutCapturerApproche";
            this.boutCapturerApproche.Size = new System.Drawing.Size(200, 45);
            this.boutCapturerApproche.TabIndex = 12;
            this.boutCapturerApproche.Text = "Capturer approche";
            this.boutCapturerApproche.UseVisualStyleBackColor = true;
            this.boutCapturerApproche.Click += new System.EventHandler(this.boutCapturerApproche_Click);
            // 
            // boutTestEnveloppe
            // 
            this.boutTestEnveloppe.Location = new System.Drawing.Point(900, 470);
            this.boutTestEnveloppe.Name = "boutTestEnveloppe";
            this.boutTestEnveloppe.Size = new System.Drawing.Size(219, 45);
            this.boutTestEnveloppe.TabIndex = 13;
            this.boutTestEnveloppe.Text = "Tester enveloppe";
            this.boutTestEnveloppe.UseVisualStyleBackColor = true;
            this.boutTestEnveloppe.Click += new System.EventHandler(this.boutTestEnveloppe_Click);
            // 
            // chkAuto
            // 
            this.chkAuto.AutoSize = true;
            this.chkAuto.Location = new System.Drawing.Point(1448, 154);
            this.chkAuto.Name = "chkAuto";
            this.chkAuto.Size = new System.Drawing.Size(69, 24);
            this.chkAuto.TabIndex = 10;
            this.chkAuto.Text = "Auto (jog)";
            this.chkAuto.UseVisualStyleBackColor = true;
            // 
            // chkOrientCam
            // 
            this.chkOrientCam.AutoSize = true;
            this.chkOrientCam.Enabled = false;
            this.chkOrientCam.Location = new System.Drawing.Point(1448, 190);
            this.chkOrientCam.Name = "chkOrientCam";
            this.chkOrientCam.Size = new System.Drawing.Size(148, 24);
            this.chkOrientCam.TabIndex = 14;
            this.chkOrientCam.Text = "Orient. caméra";
            this.chkOrientCam.UseVisualStyleBackColor = true;
            // 
            // timAuto
            // 
            this.timAuto.Interval = 1500;
            this.timAuto.Enabled = true;
            this.timAuto.Tick += new System.EventHandler(this.timAuto_Tick);
            // 
            // pbResultat
            // 
            this.pbResultat.Location = new System.Drawing.Point(1212, 225);
            this.pbResultat.Name = "pbResultat";
            this.pbResultat.Size = new System.Drawing.Size(399, 304);
            this.pbResultat.TabIndex = 11;
            this.pbResultat.TabStop = false;
            // 
            // lblEnvXMin
            // 
            this.lblEnvXMin.AutoSize = true;
            this.lblEnvXMin.Location = new System.Drawing.Point(15, 36);
            this.lblEnvXMin.Name = "lblEnvXMin";
            this.lblEnvXMin.Size = new System.Drawing.Size(60, 20);
            this.lblEnvXMin.TabIndex = 0;
            this.lblEnvXMin.Text = "X min :";
            // 
            // lblEnvXMax
            // 
            this.lblEnvXMax.AutoSize = true;
            this.lblEnvXMax.Location = new System.Drawing.Point(235, 36);
            this.lblEnvXMax.Name = "lblEnvXMax";
            this.lblEnvXMax.Size = new System.Drawing.Size(60, 20);
            this.lblEnvXMax.TabIndex = 1;
            this.lblEnvXMax.Text = "X max :";
            // 
            // lblEnvYMin
            // 
            this.lblEnvYMin.AutoSize = true;
            this.lblEnvYMin.Location = new System.Drawing.Point(15, 81);
            this.lblEnvYMin.Name = "lblEnvYMin";
            this.lblEnvYMin.Size = new System.Drawing.Size(60, 20);
            this.lblEnvYMin.TabIndex = 2;
            this.lblEnvYMin.Text = "Y min :";
            // 
            // lblEnvYMax
            // 
            this.lblEnvYMax.AutoSize = true;
            this.lblEnvYMax.Location = new System.Drawing.Point(235, 81);
            this.lblEnvYMax.Name = "lblEnvYMax";
            this.lblEnvYMax.Size = new System.Drawing.Size(60, 20);
            this.lblEnvYMax.TabIndex = 3;
            this.lblEnvYMax.Text = "Y max :";
            // 
            // lblEnvZMin
            // 
            this.lblEnvZMin.AutoSize = true;
            this.lblEnvZMin.Location = new System.Drawing.Point(15, 126);
            this.lblEnvZMin.Name = "lblEnvZMin";
            this.lblEnvZMin.Size = new System.Drawing.Size(60, 20);
            this.lblEnvZMin.TabIndex = 4;
            this.lblEnvZMin.Text = "Z min :";
            // 
            // lblEnvZMax
            // 
            this.lblEnvZMax.AutoSize = true;
            this.lblEnvZMax.Location = new System.Drawing.Point(235, 126);
            this.lblEnvZMax.Name = "lblEnvZMax";
            this.lblEnvZMax.Size = new System.Drawing.Size(60, 20);
            this.lblEnvZMax.TabIndex = 5;
            this.lblEnvZMax.Text = "Z max :";
            // 
            // lblZTravail
            // 
            this.lblZTravail.AutoSize = true;
            this.lblZTravail.Location = new System.Drawing.Point(15, 171);
            this.lblZTravail.Name = "lblZTravail";
            this.lblZTravail.Size = new System.Drawing.Size(110, 20);
            this.lblZTravail.TabIndex = 6;
            this.lblZTravail.Text = "Z travail (mm) :";
            // 
            // tbEnvXMin
            // 
            this.tbEnvXMin.Location = new System.Drawing.Point(90, 32);
            this.tbEnvXMin.Name = "tbEnvXMin";
            this.tbEnvXMin.Size = new System.Drawing.Size(80, 26);
            this.tbEnvXMin.TabIndex = 7;
            // 
            // tbEnvXMax
            // 
            this.tbEnvXMax.Location = new System.Drawing.Point(310, 32);
            this.tbEnvXMax.Name = "tbEnvXMax";
            this.tbEnvXMax.Size = new System.Drawing.Size(80, 26);
            this.tbEnvXMax.TabIndex = 8;
            // 
            // tbEnvYMin
            // 
            this.tbEnvYMin.Location = new System.Drawing.Point(90, 77);
            this.tbEnvYMin.Name = "tbEnvYMin";
            this.tbEnvYMin.Size = new System.Drawing.Size(80, 26);
            this.tbEnvYMin.TabIndex = 9;
            // 
            // tbEnvYMax
            // 
            this.tbEnvYMax.Location = new System.Drawing.Point(310, 77);
            this.tbEnvYMax.Name = "tbEnvYMax";
            this.tbEnvYMax.Size = new System.Drawing.Size(80, 26);
            this.tbEnvYMax.TabIndex = 10;
            // 
            // tbEnvZMin
            // 
            this.tbEnvZMin.Location = new System.Drawing.Point(90, 122);
            this.tbEnvZMin.Name = "tbEnvZMin";
            this.tbEnvZMin.Size = new System.Drawing.Size(80, 26);
            this.tbEnvZMin.TabIndex = 11;
            // 
            // tbEnvZMax
            // 
            this.tbEnvZMax.Location = new System.Drawing.Point(310, 122);
            this.tbEnvZMax.Name = "tbEnvZMax";
            this.tbEnvZMax.Size = new System.Drawing.Size(80, 26);
            this.tbEnvZMax.TabIndex = 12;
            // 
            // tbZTravail
            // 
            this.tbZTravail.Location = new System.Drawing.Point(150, 167);
            this.tbZTravail.Name = "tbZTravail";
            this.tbZTravail.Size = new System.Drawing.Size(80, 26);
            this.tbZTravail.TabIndex = 13;
            // 
            // boutAppliquerEnv
            // 
            this.boutAppliquerEnv.Location = new System.Drawing.Point(240, 162);
            this.boutAppliquerEnv.Name = "boutAppliquerEnv";
            this.boutAppliquerEnv.Size = new System.Drawing.Size(150, 35);
            this.boutAppliquerEnv.TabIndex = 14;
            this.boutAppliquerEnv.Text = "Appliquer";
            this.boutAppliquerEnv.UseVisualStyleBackColor = true;
            this.boutAppliquerEnv.Click += new System.EventHandler(this.boutAppliquerEnv_Click);
            // 
            // Form1
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(9F, 20F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(1648, 951);
            this.ControlBox = false;
            this.Controls.Add(this.pbResultat);
            this.Controls.Add(this.chkAuto);
            this.Controls.Add(this.boutVersRobot);
            this.Controls.Add(this.boutConnectRobot);
            this.Controls.Add(this.tbResultat);
            this.Controls.Add(this.gbParametre);
            this.Controls.Add(this.cbDeviceList);
            this.Controls.Add(this.boutQuit);
            this.Controls.Add(this.boutStop);
            this.Controls.Add(this.boutAcq);
            this.Controls.Add(this.boutInit);
            this.Controls.Add(this.pbImgAcq);
            this.Controls.Add(this.boutCapturerApproche);
            this.Controls.Add(this.boutTestEnveloppe);
            this.Controls.Add(this.chkOrientCam);
            this.Controls.Add(this.gbEnveloppe);
            this.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.Name = "Form1";
            this.Text = "Acquisition Image";
            ((System.ComponentModel.ISupportInitialize)(this.pbImgAcq)).EndInit();
            this.gbParametre.ResumeLayout(false);
            this.gbParametre.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.pbResultat)).EndInit();
            this.gbEnveloppe.ResumeLayout(false);
            this.gbEnveloppe.PerformLayout();
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.PictureBox pbImgAcq;
        private System.Windows.Forms.Button boutInit;
        private System.Windows.Forms.Button boutAcq;
        private System.Windows.Forms.Button boutStop;
        private System.Windows.Forms.Button boutQuit;
        private System.Windows.Forms.ComboBox cbDeviceList;
        private System.Windows.Forms.GroupBox gbParametre;
        private System.Windows.Forms.Label lblFreqAcq;
        private System.Windows.Forms.Label lblTpsExpo;
        private System.Windows.Forms.Label lblGain;
        private System.Windows.Forms.Button boutEcritParam;
        private System.Windows.Forms.Button boutLectParam;
        private System.Windows.Forms.ComboBox cbFormatPix;
        private System.Windows.Forms.TextBox tbFreqAcq;
        private System.Windows.Forms.TextBox tbGain;
        private System.Windows.Forms.TextBox tbTpsExpo;
        private System.Windows.Forms.Label lblFormatPix;

        private System.Windows.Forms.TextBox tbResultat;
        private System.Windows.Forms.Button boutConnectRobot;
        private System.Windows.Forms.Button boutVersRobot;
        private System.Windows.Forms.CheckBox chkAuto;
        private System.Windows.Forms.Timer timAuto;
        private System.Windows.Forms.PictureBox pbResultat;
        private System.Windows.Forms.Button boutCapturerApproche;
        private System.Windows.Forms.Button boutTestEnveloppe;
        private System.Windows.Forms.CheckBox chkOrientCam;
        private System.Windows.Forms.GroupBox gbEnveloppe;
        private System.Windows.Forms.Label lblEnvXMin;
        private System.Windows.Forms.Label lblEnvXMax;
        private System.Windows.Forms.Label lblEnvYMin;
        private System.Windows.Forms.Label lblEnvYMax;
        private System.Windows.Forms.Label lblEnvZMin;
        private System.Windows.Forms.Label lblEnvZMax;
        private System.Windows.Forms.Label lblZTravail;
        private System.Windows.Forms.TextBox tbEnvXMin;
        private System.Windows.Forms.TextBox tbEnvXMax;
        private System.Windows.Forms.TextBox tbEnvYMin;
        private System.Windows.Forms.TextBox tbEnvYMax;
        private System.Windows.Forms.TextBox tbEnvZMin;
        private System.Windows.Forms.TextBox tbEnvZMax;
        private System.Windows.Forms.TextBox tbZTravail;
        private System.Windows.Forms.Button boutAppliquerEnv;
    }
}

