using Newtonsoft.Json;

namespace Arcanum.Runtime.Saves
{
    // The projectile references the actual item after THROW. Store the resolved shot so reloading
    // between release and impact neither repeats the skill roll nor leaves a hidden item behind.
    public sealed class ThrownItemRecord
    {
        [JsonProperty] public string ActorOid, ImpactOid;
        [JsonProperty] public int StartX, StartY, LandingX, LandingY, Range, Sample, CurrentX, CurrentY;
        [JsonProperty] public bool Miss, Critical, Preparing, OnTarget, TestEdges, Fumble;
        [JsonProperty] public int Location; // HitLocation
        [JsonProperty] public uint DamageFlags;
        [JsonProperty] public int PreviousSlot = -1;

        public ThrownItemRecord Clone() => (ThrownItemRecord)MemberwiseClone();
    }
}
