using Arcanum.Runtime.Character;
using Arcanum.Script;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Backs the script VM's <see cref="IScriptGlobals"/> with the SAME state the dialog system uses —
    /// <see cref="GameState"/> (global vars/flags + story state) and the local PC's <see cref="CharacterStory"/>
    /// (quests, PC vars/flags). So a quest/flag/story set by a <c>.scr</c> script and one set by dialog land in
    /// one store, and script-set quests reach the journal (via <c>CharacterStory.SetQuest</c>'s
    /// <c>QuestChanged</c> event). The GLOBAL quest state is the game's own (<see cref="GameState.Quests"/>,
    /// engine <c>quest_gstate</c>), separate from the PC's record. Reads the player live — scripts run after
    /// the PC spawns; before that, PC-side reads return 0 and writes no-op.
    /// </summary>
    public sealed class RuntimeScriptGlobals : IScriptGlobals
    {
        private readonly GameState _game;
        private readonly LocalPlayer _player;

        public RuntimeScriptGlobals(GameState game, LocalPlayer player) { _game = game; _player = player; }

        private CharacterStory Story => _player != null && _player.Character != null ? _player.Character.Story : null;

        public int GetVar(int index) => _game != null ? _game.GlobalVar(index) : 0;
        public void SetVar(int index, int value) => _game?.SetGlobalVar(index, value);
        public int GetFlag(int index) => _game != null ? _game.GlobalFlag(index) : 0;
        public void SetFlag(int index, int value) => _game?.SetGlobalFlag(index, value);

        public int StoryState => _game != null ? _game.StoryState : 0;
        public void SetStoryState(int value) => _game?.SetStoryState(value);

        // quest_global_state_get/set: the game's own state, untouched by and not touching any PC record.
        public int GetGlobalQuestState(int quest)
            => _game != null ? _game.Quests.Get(quest) : (int)Formats.Quest.QuestState.Accepted;

        public void SetGlobalQuestState(int quest, int state) => _game?.Quests.Set(quest, state);

        public int GetPcQuestState(int quest) => Story != null ? Story.Quest(quest) : 0;
        public void SetPcQuestState(int quest, int state) => Story?.SetQuest(quest, state);
        public void SetPcQuestState(int quest, int state, object npc) => Story?.SetQuest(quest, state, npc);
        public void UnbotchPcQuest(int quest) => Story?.UnbotchQuest(quest);

        public int GetPcVar(int index) => Story != null ? Story.Var(index) : 0;
        public void SetPcVar(int index, int value) => Story?.SetVar(index, value);
        public int GetPcFlag(int index) => Story != null ? Story.Flag(index) : 0;
        public void SetPcFlag(int index, int value) => Story?.SetFlag(index, value);
    }
}
