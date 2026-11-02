using System;
using System.IO;
using System.Text.Json;
using NMS_Reader.Services;

namespace NMS_Reader.Models
{
    public class AppConfig
    {
        public string VoiceModel { get; set; } = "ruslan"; // "ruslan", "irina", "dmitri"
        public string VoiceName { get; set; } = "Руслан";
        public string ActiveProfileId { get; set; } = "factory_default";
        public string ActivePresetKey { get; set; } = "suit_male";
        public string ProtagonistPresetKey { get; set; } = "suit_male"; // Chosen voice for protagonist's thoughts
        public double SpeakingRate { get; set; } = 1.0;
        public string CharacterMode { get; set; } = "suit_male";

        // Neural Synthesis Nuances
        public double NoiseScale { get; set; } = 0.67;     // Expressiveness / emotional variability (0.2 - 1.0)
        public double SentenceSilence { get; set; } = 0.25;// Pause between sentences in seconds (0.1 - 0.8)

        // Audio DSP Effects
        public double PitchShift { get; set; } = 1.0;
        public double FormantShift { get; set; } = 1.0; // Vocal tract scaling (0.75 - 1.30)
        public double BassGainDb { get; set; } = 0.0;
        public double TrebleGainDb { get; set; } = 0.0;
        public double ReverbWet { get; set; } = 0.0;
        public double EchoWet { get; set; } = 0.0;
        public double ExosuitMix { get; set; } = 0.0; // 0.0 to 1.0 (smooth blend of helmet intercom)
        public bool CyberEffect { get; set; } = false;
        public bool ExosuitRadio { get; set; } = false;
        public bool IntercomClicks { get; set; } = true; // Radio onset click & squelch tail
        public bool ProceduralNpcVariance { get; set; } = true; // Deterministic vocal seed per NPC
        public bool GekThroat { get; set; } = false;
        public bool MonolithChorus { get; set; } = false;
        public bool WarmDrive { get; set; } = false;
        public bool StudioCompressor { get; set; } = true;
        public bool HoloterminusEffect { get; set; } = false; // Artemis & Apollo space holo-carrier & tape flutter

        // Audio Immersion & Ducking
        public bool GameDuckingEnabled { get; set; } = true; // Smoothly duck NMS audio during speech
        public double GameDuckingVolume { get; set; } = 0.35; // 35% of game volume during dialogue

        // Scanning & Automation
        public bool SkipTitle { get; set; } = true;
        public bool SkipChoices { get; set; } = true;
        public bool MinimizeToTray { get; set; } = true;
        public bool AutoDetectEnabled { get; set; } = false;
        public bool OnlyInNms { get; set; } = true;

        public int XMinPercent { get; set; } = 5;
        public int XMaxPercent { get; set; } = 62;
        public int YMinPercent { get; set; } = 45;
        public int YMaxPercent { get; set; } = 96;

        public static string GetConfigPath()
        {
            string p1 = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
            if (File.Exists(p1)) return p1;
            string p2 = Path.Combine(Directory.GetCurrentDirectory(), "config.json");
            if (File.Exists(p2)) return p2;
            string p3 = Path.Combine(AppContext.BaseDirectory, "config.json");
            if (File.Exists(p3)) return p3;
            return p1;
        }

        public AudioEffectsConfig GetAudioEffectsConfig() => new()
        {
            PitchShift = PitchShift,
            FormantShift = FormantShift,
            BassGainDb = BassGainDb,
            TrebleGainDb = TrebleGainDb,
            ReverbWet = ReverbWet,
            EchoWet = EchoWet,
            CyberEffect = CyberEffect,
            ExosuitRadio = ExosuitRadio,
            IntercomClicks = IntercomClicks,
            ProceduralNpcVariance = ProceduralNpcVariance,
            ExosuitMix = ExosuitMix,
            GekThroat = GekThroat,
            MonolithChorus = MonolithChorus,
            WarmDrive = WarmDrive,
            StudioCompressor = StudioCompressor,
            HoloterminusEffect = HoloterminusEffect,
            CharacterMode = CharacterMode
        };

        public static AppConfig Load()
        {
            try
            {
                string path = GetConfigPath();
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    var options = new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true,
                        ReadCommentHandling = JsonCommentHandling.Skip,
                        AllowTrailingCommas = true
                    };
                    var cfg = JsonSerializer.Deserialize<AppConfig>(json, options);
                    if (cfg != null)
                    {
                        if (cfg.XMaxPercent > 70) cfg.XMaxPercent = 62;
                        return cfg;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[AppConfig] Load error: {ex}");
            }

            var def = new AppConfig();
            def.Save();
            return def;
        }

        public void Save()
        {
            try
            {
                var options = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                };
                string json = JsonSerializer.Serialize(this, options);
                File.WriteAllText(GetConfigPath(), json, new System.Text.UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[AppConfig] Save error: {ex}");
            }
        }
    }
}
