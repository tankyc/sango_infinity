using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Sango.Core;
using Sango.Mod;

namespace Sango.Render
{
    public enum TroopRemark { TacticMiss, StrategyMiss, Assist, Rout, Victory }

    /// <summary>演出专用台词。按对手、主将、性格逐项回退，轮换不消耗战斗随机数。</summary>
    public sealed class TroopSpeechBook
    {
        public const string ConfigPath = "Data/Common/TroopSpeech.json";

        public sealed class Lines
        {
            public string name;
            public string[] tacticMiss, strategyMiss, assist, rout, victory;
            public Dictionary<int, Lines> versus;

            public string[] Get(TroopRemark cue)
            {
                switch (cue)
                {
                    case TroopRemark.TacticMiss: return tacticMiss;
                    case TroopRemark.StrategyMiss: return strategyMiss;
                    case TroopRemark.Assist: return assist;
                    case TroopRemark.Rout: return rout;
                    case TroopRemark.Victory: return victory;
                    default: return null;
                }
            }
        }

        public Dictionary<int, Lines> personalities = new Dictionary<int, Lines>();
        public Dictionary<int, Lines> officers = new Dictionary<int, Lines>();
        readonly Dictionary<string[], int> nextLine = new Dictionary<string[], int>();

        public static TroopSpeechBook Load()
        {
            TroopSpeechBook book = null;
            try
            {
                ModManager.Instance.LoadFile(ConfigPath, file =>
                    book = JsonConvert.DeserializeObject<TroopSpeechBook>(File.ReadAllText(file)));
            }
            catch (Exception e)
            {
                Log.Warning($"战场台词加载失败，使用简短口令。{e.Message}");
            }
            return book ?? new TroopSpeechBook();
        }

        // 剧本可能用同一个 Id 放别的武将，带自称的台词不能串人。
        static Lines Match(Dictionary<int, Lines> table, Person person)
        {
            return person != null && table != null && table.TryGetValue(person.Id, out var lines)
                && lines?.name == person.Name ? lines : null;
        }

        string Pick(Lines lines, TroopRemark cue)
        {
            string[] choices = lines?.Get(cue);
            if (choices == null || choices.Length == 0) return null;
            nextLine.TryGetValue(choices, out int start);
            for (int i = 0; i < choices.Length; i++)
            {
                int index = (start + i) % choices.Length;
                if (string.IsNullOrWhiteSpace(choices[index])) continue;
                nextLine[choices] = (index + 1) % choices.Length;
                return choices[index];
            }
            return null;
        }

        public string Select(TroopRemark cue, Person speaker, Person opponent = null)
        {
            if (speaker == null) return null;
            Lines officer = Match(officers, speaker);
            string text = Pick(Match(officer?.versus, opponent), cue) ?? Pick(officer, cue);
            if (text != null) return text;

            int kind = speaker.PersonalityKind;
            if (personalities != null)
            {
                if (!personalities.TryGetValue(kind, out var style))
                    personalities.TryGetValue(speaker.Seikaku + 1, out style);
                text = Pick(style, cue);
                if (text != null) return text;
            }
            switch (cue)
            {
                case TroopRemark.TacticMiss: return "就这点本事？";
                case TroopRemark.StrategyMiss: return "此计休想瞒过我！";
                case TroopRemark.Assist: return "援军在此！";
                case TroopRemark.Rout: return "阵脚已乱，快撤！";
                case TroopRemark.Victory: return "敌阵已破！";
                default: return null;
            }
        }
    }
}
