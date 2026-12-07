// =============================================================================
// NiryoRobot.cs
// Classe de commande du Niryo via Modbus TCP (EasyModbus), extraite de la
// logique du projet Niryo_1 : mêmes registres.
//
//   Reg 74 (coil écrit en register) : mode de déplacement 0=joint / 1=XYZ / 2=linéaire
//   Regs 62/64/66 (floats)          : X, Y, Z en mètres (le robot reçoit /1000)
//   Regs 68/70/72 (floats)          : roll, pitch, yaw en radians
//   Regs 50..60   (floats)          : joints J1..J6 en radians
//   Coil 113                        : start mouvement
//   Coil 117                        : collision détectée (reset)
//   Coil 116                        : calibrage
//   Coil 51                         : outil on/off
//
// Dépendance NuGet : EasyModbus (déjà référencée dans votre projet Niryo_1).
// A ajouter au projet caméra (AppCamera) OU au projet Niryo_1 : namespace au choix.
// =============================================================================

using System;
using System.Collections.Generic;
using System.Threading;
using EasyModbus;

namespace AppCamera
{
    public class NiryoRobot
    {
        private readonly string m_ip;
        private readonly int m_port;
        private ModbusClient m_client;

        public bool Connecte { get; private set; }

        // Registres (identiques au projet Niryo_1)
        private const int REG_MODE = 74;
        private const int REG_X = 62, REG_Y = 64, REG_Z = 66;
        private const int REG_ROLL = 68, REG_PITCH = 70, REG_YAW = 72;
        private const int REG_J1 = 50;
        private const int COIL_START = 113;
        private const int COIL_COLLISION = 117;
        private const int COIL_OUTIL = 51;

        public NiryoRobot(string ip, int port = 5020)
        {
            m_ip = ip;
            m_port = port;
        }

        public void Connecter()
        {
            m_client = new ModbusClient(m_ip, m_port);
            m_client.ConnectionTimeout = 100000;
            m_client.Connect();
            while (!m_client.Connected) Thread.Sleep(100);
            Connecte = true;
        }

        public void Deconnecter()
        {
            if (m_client != null) m_client.Disconnect();
            Connecte = false;
        }

        // ---------------------------------------------------------------------
        // Conversion float -> 2 registres Modbus (même convention que Niryo_1)
        // ---------------------------------------------------------------------
        // ATTENTION : ordre des registres IDENTIQUE au projet Niryo_1 qui
        // fonctionne (registers[0] = poids forts). Toute inversion donne des
        // floats illisibles pour le robot, qui rejette la consigne en silence.
        private static int[] FloatVersRegistres(float value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            int[] registers = new int[2];
            registers[1] = (bytes[0] << 8 | bytes[1]);
            registers[0] = (bytes[2] << 8 | bytes[3]);
            return registers;
        }

        private static float RegistresVersFloat(int[] registers)
        {
            byte[] bytes = new byte[4];
            bytes[0] = (byte)(registers[1] >> 8);
            bytes[1] = (byte)(registers[1] & 0xFF);
            bytes[2] = (byte)(registers[0] >> 8);
            bytes[3] = (byte)(registers[0] & 0xFF);
            return BitConverter.ToSingle(bytes, 0);
        }

        private void SetMode(int moveType)
        {
            m_client.WriteSingleRegister(REG_MODE, moveType);   // 0 joint, 1 XYZ, 2 linéaire
        }

        // ---------------------------------------------------------------------
        // Déplacement XYZ + RPY. x,y,z en MÈTRES ; r,p,y en RADIANS.
        // (Si vous avez des mm, utilisez la surcharge XyzRpMilim ci-dessous.)
        // ---------------------------------------------------------------------
        public void MoveXYZRPY(double x, double y, double z,
                               double roll, double pitch, double yaw)
        {
            MoveXYZRPY((float)x, (float)y, (float)z,
                       (float)roll, (float)pitch, (float)yaw);
        }

        public void MoveXYZRPY(float x, float y, float z,
                               float roll, float pitch, float yaw)
        {
            SetMode(1);

            m_client.WriteMultipleRegisters(REG_X, FloatVersRegistres(x / 1000f));
            m_client.WriteMultipleRegisters(REG_Y, FloatVersRegistres(y / 1000f));
            m_client.WriteMultipleRegisters(REG_Z, FloatVersRegistres(z / 1000f));
            m_client.WriteMultipleRegisters(REG_ROLL, FloatVersRegistres(roll));
            m_client.WriteMultipleRegisters(REG_PITCH, FloatVersRegistres(pitch));
            m_client.WriteMultipleRegisters(REG_YAW, FloatVersRegistres(yaw));

            DemarrerMouvement();
        }

        // Surcharge pratique : x, y, z en millimètres.
        public void MoveXYZRpMilim(double xMM, double yMM, double zMM,
                                   double roll, double pitch, double yaw)
        {
            MoveXYZRPY(xMM, yMM, zMM, roll, pitch, yaw);
        }

        private void DemarrerMouvement()
        {
            m_client.WriteSingleCoil(COIL_START, true);
        }

        // ---------------------------------------------------------------------
        // ENVELOPPE DE TRAVAIL VALIDÉE À LA MAIN (mm, base robot)
        //
        // Beaucoup de poses 6D sont inatteignables pour le Ned 2, même dans
        // Niryo Studio. On définit donc une PETITE boîte de travail centrée
        // sur une pose de référence vérifiée : à l'intérieur, tout est
        // atteignable. Procédure de calibration :
        //   1. Dans Niryo Studio, trouvez une pose centrale confortable
        //      (outil vers le bas) : notez x, y, z (en mm).
        //   2. Autour de cette pose, explorez +/- 60-80 mm dans chaque direction
        //      et notez où ça coince : ça donne les bornes ci-dessous.
        //   3. Vérifiez avec TesterEnveloppe() (voir plus bas) : le robot doit
        //      visiter les 8 coins sans jamais être rejeté.
        // ---------------------------------------------------------------------
        public double EnvXMin = 100, EnvXMax = 300;    // mm
        public double EnvYMin = 0, EnvYMax = 300;   // mm
        public double EnvZMin = 100, EnvZMax = 300;     // mm

        public bool DansEnveloppe(double xMM, double yMM, double zMM)
        {
            return xMM >= EnvXMin && xMM <= EnvXMax
                && yMM >= EnvYMin && yMM <= EnvYMax
                && zMM >= EnvZMin && zMM <= EnvZMax;
        }

        private double[] ClampEnveloppe(double xMM, double yMM, double zMM)
        {
            return new[]
            {
                Math.Max(EnvXMin, Math.Min(EnvXMax, xMM)),
                Math.Max(EnvYMin, Math.Min(EnvYMax, yMM)),
                Math.Max(EnvZMin, Math.Min(EnvZMax, zMM))
            };
        }

        // ---------------------------------------------------------------------
        // POSE D'APPROCHE : le point de départ du pilotage incrémental doit
        // déjà être proche de la zone de travail (outil vers le bas, au-dessus
        // de l'enveloppe). Une pose joints quelconque (bras vertical) rend les
        // translations en ligne droite irréalisables -> consignes refusées.
        // CapturerApproche() mémorise la pose JOINTS actuelle du robot : placez
        // d'abord le bras à la bonne hauteur via Niryo Studio, puis capturez.
        // ---------------------------------------------------------------------
        public float[] JointsApproche = null;   // J1..J6 (rad), null = non capturée

        public float[] LireJoints()
        {
            var j = new float[6];
            for (int i = 0; i < 6; i++)
            {
                int address = REG_J1 + i * 2;
                int[] rawData = m_client.ReadInputRegisters(address, 2);
                j[i] = RegistresVersFloat(rawData);
            }
            return j;
        }

        public void CapturerApproche()
        {
            JointsApproche = LireJoints();
        }

        public void AllerApproche()
        {
            if (JointsApproche == null)
                throw new Exception("Pose d'approche non capturée : placez le bras au-dessus de la zone de travail puis cliquez 'Capturer approche'.");
            SetMode(0);
            int[] regs = new int[12];
            for (int i = 0; i < 6; i++)
            {
                int[] r = FloatVersRegistres(JointsApproche[i]);
                regs[2 * i] = r[0];
                regs[2 * i + 1] = r[1];
            }
            m_client.WriteMultipleRegisters(REG_J1, regs);
            DemarrerMouvement();
            AttendreFinMouvement();
        }

        // ---------------------------------------------------------------------
        // PILOTAGE INCRÉMENTAL
        //
        // On lit la pose ACTUELLE du robot, on calcule le delta vers la cible,
        // et on avance par petits pas BORNÉS, chaque pas restant DANS LA BOÎTE.
        // Le robot ne reçoit jamais de pose absolue éloignée : chaque consigne
        // est un petit déplacement relatif depuis la pose courante.
        // ---------------------------------------------------------------------
        public const double PAS_MAX_MM = 25.0;     // incrément max par pas (translation)
        public const double PAS_MAX_RAD = 0.10;    // incrément max par pas (rotation)
        public const double TOLERANCE_MM = 4.0;    // convergence translation
        public const double TOLERANCE_RAD = 0.03;  // convergence rotation

        /// Consigne interne : pose ABSOLUE en mètres + radians (écriture
        /// directe des registres, sans conversion mm -> m).
        private void MovePoseMetres(double x, double y, double z,
                                    double roll, double pitch, double yaw)
        {
            SetMode(1);
            m_client.WriteMultipleRegisters(REG_X, FloatVersRegistres((float)x));
            m_client.WriteMultipleRegisters(REG_Y, FloatVersRegistres((float)y));
            m_client.WriteMultipleRegisters(REG_Z, FloatVersRegistres((float)z));
            m_client.WriteMultipleRegisters(REG_ROLL, FloatVersRegistres((float)roll));
            m_client.WriteMultipleRegisters(REG_PITCH, FloatVersRegistres((float)pitch));
            m_client.WriteMultipleRegisters(REG_YAW, FloatVersRegistres((float)yaw));
            DemarrerMouvement();
        }

        private static double ClampAbs(double v, double max)
            => v > max ? max : (v < -max ? -max : v);

        /// <summary>Raison du dernier échec d'AllerVersIncrements (diagnostic).</summary>
        public string DerniereRaison = "";

        /// Va vers la cible (mm + radians) par increments relatifs bornés.
        /// La cible ET chaque pas sont clampés dans l'enveloppe validée.
        /// Retourne true si la cible est atteinte dans maxPas pas.
        public bool AllerVersIncrements(double xMM, double yMM, double zMM,
                                        double roll, double pitch, double yaw,
                                        bool garderOrientation, int maxPas = 12)
        {
            DerniereRaison = "";

            // 1) la cible doit être dans l'enveloppe validée : sinon on refuse
            //    AVANT tout mouvement (pas de pose 6D hasardeuse).
            if (!DansEnveloppe(xMM, yMM, zMM))
            {
                DerniereRaison = string.Format(
                    "Cible hors enveloppe validée : ({0:F0}, {1:F0}, {2:F0}) mm " +
                    "dans X[{3:F0};{4:F0}] Y[{5:F0};{6:F0}] Z[{7:F0};{8:F0}]",
                    xMM, yMM, zMM, EnvXMin, EnvXMax, EnvYMin, EnvYMax, EnvZMin, EnvZMax);
                return false;
            }

            double cibleX = xMM / 1000.0;   // mm -> m
            double cibleY = yMM / 1000.0;
            double cibleZ = zMM / 1000.0;

            for (int pas = 0; pas < maxPas; pas++)
            {
                float[] pose = LireXYZRPY();    // pose actuelle : m + rad

                double dx = cibleX - pose[0];
                double dy = cibleY - pose[1];
                double dz = cibleZ - pose[2];
                double dr = roll - pose[3];
                double dp = pitch - pose[4];
                double dyw = yaw - pose[5];

                // convergence ?
                double distMm = Math.Sqrt(dx * dx + dy * dy + dz * dz) * 1000.0;
                double rotMax = Math.Max(Math.Abs(dr), Math.Max(Math.Abs(dp), Math.Abs(dyw)));
                if (distMm < TOLERANCE_MM && rotMax < TOLERANCE_RAD)
                    return true;

                // pas borné (incrément relatif)
                double pasM = PAS_MAX_MM / 1000.0;
                dx = ClampAbs(dx, pasM);
                dy = ClampAbs(dy, pasM);
                dz = ClampAbs(dz, pasM);
                dr = ClampAbs(dr, PAS_MAX_RAD);
                dp = ClampAbs(dp, PAS_MAX_RAD);
                dyw = ClampAbs(dyw, PAS_MAX_RAD);

                if (garderOrientation)
                { dr = dp = dyw = 0; }   // on garde l'orientation actuelle du robot

                // le PAS cible est clampé dans la boîte : le robot ne peut
                // physiquement pas en sortir, quel que soit l'incrément demandé.
                double[] pasCibleMm = ClampEnveloppe(
                    (pose[0] + dx) * 1000.0,
                    (pose[1] + dy) * 1000.0,
                    (pose[2] + dz) * 1000.0);

                MovePoseMetres(pasCibleMm[0] / 1000.0, pasCibleMm[1] / 1000.0, pasCibleMm[2] / 1000.0,
                               pose[3] + dr, pose[4] + dp, pose[5] + dyw);
                AttendreFinMouvement();

                // Vérification : la pose a-t-elle réellement changé ? Si le robot
                // a rejeté la consigne (registres illisibles, mode wrong, collision,
                // apprentissage...), il ne bouge pas et on le sait tout de suite.
                Thread.Sleep(100);
                float[] poseApres = LireXYZRPY();
                double bougeMm = Math.Sqrt(
                    Math.Pow((poseApres[0] - pose[0]) * 1000, 2) +
                    Math.Pow((poseApres[1] - pose[1]) * 1000, 2) +
                    Math.Pow((poseApres[2] - pose[2]) * 1000, 2));
                if (bougeMm < 1.0)
                {
                    DerniereRaison = string.Format(
                        "Consigne refusée par le robot au pas {0} (pose inchangée)." + Environment.NewLine +
                        "Vérifiez : mode apprentissage OFF, collisions, outil détecté," + Environment.NewLine +
                        "et l'ordre des registres de FloatVersRegistres (doit correspondre" + Environment.NewLine +
                        "au projet Niryo_1).",
                        pas + 1);
                    return false;
                }
            }

            DerniereRaison = "Cible non atteinte après " + maxPas + " pas bornés.";
            return false;
        }

        // ---------------------------------------------------------------------
        // VALIDATION DE L'ENVELOPPE : à lancer une fois, robot placé au CENTRE
        // de la boîte (via Niryo Studio ou une pose joints). Le robot visite
        // les 8 coins par petits incréments ; si un coin est rejeté, réduisez
        // la boîte jusqu'à ce que tout passe.
        // ---------------------------------------------------------------------
        public List<string> TesterEnveloppe(int demiPasMm = 20)
        {
            var rapport = new List<string>();
            double[] centre = new double[0];
            {
                float[] pose = LireXYZRPY();
                centre = new[] { pose[0] * 1000.0, pose[1] * 1000.0, pose[2] * 1000.0 };
            }

            int n = 0;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        n++;
                        double cx = Math.Min(Math.Max(centre[0], EnvXMin + demiPasMm), EnvXMax - demiPasMm);
                        double cy = Math.Min(Math.Max(centre[1], EnvYMin + demiPasMm), EnvYMax - demiPasMm);
                        double cz = Math.Min(Math.Max(centre[2], EnvZMin + demiPasMm), EnvZMax - demiPasMm);

                        double coinX = Math.Min(Math.Max(cx + sx * demiPasMm, EnvXMin), EnvXMax);
                        double coinY = Math.Min(Math.Max(cy + sy * demiPasMm, EnvYMin), EnvYMax);
                        double coinZ = Math.Min(Math.Max(cz + sz * demiPasMm, EnvZMin), EnvZMax);

                        bool ok = AllerVersIncrements(coinX, coinY, coinZ,
                                                      0, 0, 0, garderOrientation: true, maxPas: 12);
                        rapport.Add(string.Format("Coin {0} ({1:+#;-#;0},{2:+#;-#;0},{3:+#;-#;0}) : {4}",
                            n, sx * demiPasMm, sy * demiPasMm, sz * demiPasMm,
                            ok ? "OK" : "REFUSÉ (" + DerniereRaison + ")"));
                    }
            return rapport;
        }

        // ---------------------------------------------------------------------
        // Déplacement en joints (test de validité de la liaison Modbus)
        // ---------------------------------------------------------------------
        public void MoveJoints(float j1, float j2, float j3, float j4, float j5, float j6)
        {
            SetMode(0);
            int[] regs = new int[12];
            float[] j = { j1, j2, j3, j4, j5, j6 };
            for (int i = 0; i < 6; i++)
            {
                int[] r = FloatVersRegistres(j[i]);
                regs[2 * i] = r[0];
                regs[2 * i + 1] = r[1];
            }
            m_client.WriteMultipleRegisters(REG_J1, regs);
            DemarrerMouvement();
        }

        // ---------------------------------------------------------------------
        // Outil et états
        // ---------------------------------------------------------------------
        public void OutilOn() { m_client.WriteSingleCoil(COIL_OUTIL, true); }
        public void OutilOff() { m_client.WriteSingleCoil(COIL_OUTIL, false); }

        public bool EnMouvement()
        {
            return m_client.ReadCoils(COIL_START, 1)[0];
        }

        // Bloque tant que le robot bouge (avec garde-fou en temps)
        public void AttendreFinMouvement(int timeoutMs = 30000)
        {
            int t0 = Environment.TickCount;
            while (EnMouvement())
            {
                Thread.Sleep(10);
                if (Environment.TickCount - t0 > timeoutMs)
                    throw new TimeoutException("Niryo : mouvement non terminé dans le temps imparti.");
            }
        }

        public void AnnulerCollision()
        {
            if (m_client.ReadCoils(COIL_COLLISION, 1)[0])
                m_client.WriteSingleCoil(COIL_COLLISION, false);
        }

        // Lecture position XYZ + RPY courante du robot (m / rad)
        public float[] LireXYZRPY()
        {
            var res = new float[6];
            for (int i = 0; i < 6; i++)
            {
                int address = 62 + i * 2;
                int[] rawData = m_client.ReadInputRegisters(address, 2);
                res[i] = RegistresVersFloat(rawData);
            }
            return res;
        }
    }
}