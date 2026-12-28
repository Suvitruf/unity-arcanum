namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// Transient combat conditions a critter can be under (engine <c>OCF_*</c> flags: stunned, knocked down,
    /// crippled, blinded). Stun/knockdown are timed; cripple/blind persist until healed. These feed
    /// the to-hit math and gate actions. Spell stun advances centrally in real time or consumes
    /// animation cycles on the affected actor's turn; the world ticks the rest for everybody.
    /// </summary>
    public sealed class CritterStatus
    {
        public float StunTime;       // seconds of stun remaining
        public int StunCycles;
        public float StunCycleSeconds, StunCycleRemaining;
        public float ProneTime;      // seconds knocked down remaining, standing up included
        internal float RiseTime;     // how many of them the clip of standing up takes
        internal bool SeenStanding;  // false until the world has seen it on its feet: a loaded body lies already
        internal bool HeldDown;      // laid down by a script (anim_goal_make_knockdown): a pose until it moves
        internal int DeathClip;      // the clip the killing blow asked for, 0 = the ordinary fall
        public bool Blind;
        public bool CrippledArm;
        public bool CrippledLeg;

        public bool IsStunned => StunTime > 0f;
        public bool IsProne => ProneTime > 0f;

        /// <summary>Can't take a combat action right now (stunned or knocked down).</summary>
        public bool Incapacitated => IsStunned || IsProne;

        public void Tick(float dt)
        {
            if (StunCycles == 0 && StunTime > 0f) StunTime -= dt;
            if (ProneTime > 0f) ProneTime -= dt;
        }

        public void Stun(float seconds) { if (seconds > StunTime) StunTime = seconds; }

        /// <summary>AG_ANIMATE_STUNNED stores (20-CON)/2 clip cycles; even zero plays one clip.</summary>
        public void ApplyStunCycles(int cycles, float cycleSeconds)
        {
            StunCycles = System.Math.Max(1, cycles);
            StunCycleSeconds = System.Math.Max(0.001f, cycleSeconds);
            StunCycleRemaining = StunCycleSeconds;
            StunTime = StunCycles * StunCycleSeconds;
        }

        /// <summary>Real-time animation cycles; the central simulation pauses this clock in turn-based combat.</summary>
        public bool TickSpellStun(float dt)
        {
            if (StunCycles <= 0 || dt <= 0f) return false;
            StunCycleRemaining -= dt;
            while (StunCycleRemaining <= 0f && StunCycles > 0)
            {
                StunCycles--;
                StunCycleRemaining += StunCycleSeconds;
            }
            if (StunCycles <= 0) { ClearStun(); return true; }
            StunTime = (StunCycles - 1) * StunCycleSeconds + StunCycleRemaining;
            return false;
        }

        /// <summary>sub_427000 consumes three cycles only when the affected actor's own turn is skipped.</summary>
        public bool ConsumeStunTurn()
        {
            if (StunCycles <= 0) return false;
            StunCycles -= 3;
            if (StunCycles <= 0) ClearStun();
            else StunTime = (StunCycles - 1) * StunCycleSeconds + StunCycleRemaining;
            return true;
        }

        public void ClearStun()
        {
            StunTime = 0f;
            StunCycles = 0;
            StunCycleSeconds = StunCycleRemaining = 0f;
        }
        public void Knockdown(float seconds) { if (seconds > ProneTime) ProneTime = seconds; }

        /// <summary>One-word state for the combat HUD, or null if normal.</summary>
        public string Label =>
            IsStunned ? "stunned" : IsProne ? "prone" : Blind ? "blind" : CrippledArm ? "armless" : CrippledLeg ? "lamed" : null;
    }
}
