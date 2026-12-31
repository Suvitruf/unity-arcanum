using System.Collections.Generic;
using Newtonsoft.Json;

namespace Arcanum.Runtime.Character
{
    // Offsets from line 34 in logbk_ui.mes.
    public enum InjuryKind { Blind, Arm, Leg, Scar }

    public readonly struct LogbookInjury
    {
        public readonly InjuryKind Kind;
        public readonly string Attacker;
        public readonly int Description;

        [JsonConstructor]
        public LogbookInjury(InjuryKind kind, string attacker, int description = 0)
        {
            Kind = kind;
            Attacker = attacker;
            Description = description;
        }
    }

    /// <summary>Kill records and injury history in the PC's logbook (game/logbook.c).</summary>
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class Logbook
    {
        public readonly struct Record
        {
            public readonly string Name;
            public readonly int Value;

            [JsonConstructor]
            public Record(string name, int value)
            {
                Name = name;
                Value = value;
            }
        }

        [JsonProperty] public int TotalKills { get; private set; }
        [JsonProperty] public Record Strongest { get; private set; }
        [JsonProperty] public Record Weakest { get; private set; }
        [JsonProperty] public Record MostGood { get; private set; }
        [JsonProperty] public Record MostEvil { get; private set; }
        [JsonProperty] public Record MostMagical { get; private set; }
        [JsonProperty] public Record MostTechnical { get; private set; }
        [JsonProperty("injuries")] private List<LogbookInjury> _injuries = new List<LogbookInjury>();
        public IReadOnlyList<LogbookInjury> Injuries => _injuries;

        public event System.Action Changed;

        public void AddKill(string name, int level, int alignment, int aptitude)
        {
            TotalKills++;
            if (TotalKills == 1 || level >= Strongest.Value) Strongest = new Record(name, level);
            if (TotalKills == 1 || level <= Weakest.Value) Weakest = new Record(name, level);
            if (alignment > 0 && alignment >= MostGood.Value) MostGood = new Record(name, alignment);
            if (alignment < 0 && alignment <= MostEvil.Value) MostEvil = new Record(name, alignment);
            if (aptitude > 0 && aptitude >= MostMagical.Value) MostMagical = new Record(name, aptitude);
            if (aptitude < 0 && aptitude <= MostTechnical.Value) MostTechnical = new Record(name, aptitude);
            Changed?.Invoke();
        }

        public void AddInjury(LogbookInjury injury)
        {
            _injuries.Add(injury);
            Changed?.Invoke();
        }

        /// <summary>Gives everybody in the book the name he has in another language.</summary>
        internal void Rename(System.Func<string, string> nameOf)
        {
            Record In(Record record) => new Record(nameOf(record.Name), record.Value);
            Strongest = In(Strongest);
            Weakest = In(Weakest);
            MostGood = In(MostGood);
            MostEvil = In(MostEvil);
            MostMagical = In(MostMagical);
            MostTechnical = In(MostTechnical);
            _injuries = _injuries.ConvertAll(injury => new LogbookInjury(injury.Kind, nameOf(injury.Attacker), injury.Description));
        }

        internal Logbook Clone()
        {
            var copy = (Logbook)MemberwiseClone();
            copy._injuries = new List<LogbookInjury>(_injuries);
            copy.Changed = null;
            return copy;
        }
    }
}
