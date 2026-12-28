using System;
using System.Collections.Generic;
using System.Reflection;
using ApanasikDI;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Runtime;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Controls;
using Arcanum.Runtime.UI;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>What the application lends to every component, for those that a test makes: devices that are never touched,
    /// the default keys and the settings of the machine. Nothing is being aimed.</summary>
    internal static class TestServices
    {
        private sealed class NoBindings : IKeyBindingStore
        {
            private readonly Dictionary<GameAction, KeyCode> _keys = new Dictionary<GameAction, KeyCode>();
            public bool TryGet(GameAction action, out KeyCode key) => _keys.TryGetValue(action, out key);
            public void Set(GameAction action, KeyCode key) => _keys[action] = key;
            public void Remove(GameAction action) => _keys.Remove(action);
        }

        /// <param name="lend">Registers what else the component is to be given.</param>
        public static T AddServed<T>(this GameObject host, Action<Container> lend = null) where T : MonoBehaviour
        {
            using var services = new Container("test");
            services.RegisterSingleton(new ClientSettings());
            services.RegisterSingleton(new GameInput(() => 0, () => 0f));
            services.RegisterSingleton(new Targeting());
            services.RegisterSingleton(c => new InputMap(new GameInputKeySource(c.Resolve<GameInput>()), new NoBindings()));
            services.RegisterSingleton(_ => new GameTexts(null));
            services.RegisterSingleton(c => new GameTables(null, c.Resolve<GameTexts>()));
            services.RegisterSingleton(_ => new ProtoLibrary(null));
            services.RegisterSingleton(_ => new ObjectArt(null));
            services.RegisterSingleton(c => new HudMessages(null, c.Resolve<GameTexts>(), c.Resolve<GameTables>(), c.Resolve<ProtoLibrary>(), new LocalPlayer()));
            services.RegisterSingleton(c => new HeroIdentity(new LocalPlayer(), c.Resolve<GameTables>()));
            services.RegisterSingleton(c => new PortraitGallery(c.Resolve<GameTexts>(), null, c.Resolve<HeroIdentity>(), new LocalPlayer()));
            var made = host.AddComponent<T>();
            if (made is ArcanumSectorDemo world) RegisterParts(services, world);
            lend?.Invoke(services);
            return Serve(services, made);
        }

        private static T Serve<T>(Container services, T made)
        {
            try
            {
                services.InjectInto(made);
            }
            catch (InvalidOperationException)
            {
                // The rest of what it asks for belongs to a session. The test sets what it needs of that.
            }

            return made;
        }

        /// <summary>The tables a test world was given, to put its own in.</summary>
        public static GameTables TablesOf(ArcanumSectorDemo world)
            => (GameTables)typeof(ArcanumSectorDemo).GetField("_tables", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(world);

        /// <summary>One of the parts a test world was given.</summary>
        public static T PartOf<T>(ArcanumSectorDemo world) where T : class
        {
            foreach (FieldInfo field in typeof(ArcanumSectorDemo).GetFields(BindingFlags.NonPublic | BindingFlags.Instance))
                if (field.FieldType == typeof(T)) return (T)field.GetValue(world);
            return null;
        }

        // The parts of the world that are objects of their own.
        private static void RegisterParts(Container services, ArcanumSectorDemo world)
        {
            services.RegisterSingleton(Serve(services, world.gameObject.AddComponent<Cutscenes>()));
            services.RegisterSingleton(c => new TownMapBook(null, c.Resolve<GameTexts>()));
            services.RegisterSingleton(_ => new Hotkeys(world));
            services.RegisterSingleton(c => new FollowerOrders(world, c.Resolve<GameTexts>(), c.Resolve<Targeting>()));
            services.RegisterSingleton(_ => new SectorFiles(null));
            services.RegisterSingleton(c => new ItemPictures(c.Resolve<ObjectArt>(), null));
            services.RegisterSingleton(c => new ItemRules(world, c.Resolve<HeroIdentity>(), c.Resolve<ObjectArt>(), c.Resolve<ItemPictures>()));
            services.RegisterSingleton(c => new Packs(world, c.Resolve<ItemRules>(), c.Resolve<GameTexts>(), c.Resolve<HudMessages>()));
            services.RegisterSingleton(_ => new WorldMaterials());
            services.RegisterSingleton(_ => new WorldLight(world, null, null, null));
            services.RegisterSingleton(c => new SunShadows(world, c.Resolve<WorldLight>(), c.Resolve<WorldMaterials>()));
            services.RegisterSingleton(c => new ObjectBuilder(c.Resolve<ProtoLibrary>(), c.Resolve<GameTexts>(), c.Resolve<ObjectArt>(), null,
                c.Resolve<WorldMaterials>(), c.Resolve<WorldLight>(), c.Resolve<SunShadows>(), () => false));
            services.RegisterSingleton(c => new SectorLoader(world, null, c.Resolve<SectorFiles>(), c.Resolve<ProtoLibrary>(), c.Resolve<GameTables>(),
                c.Resolve<ObjectArt>(), null, c.Resolve<WorldMaterials>(), c.Resolve<WorldLight>(), c.Resolve<ObjectBuilder>()));
            services.RegisterSingleton(_ => new ActorControllers());
            services.RegisterSingleton(c => new SpellTargets(world, c.Resolve<ActorControllers>()));
            services.RegisterSingleton(c => new Hazards(world, c.Resolve<SpellTargets>(), c.Resolve<ObjectArt>(), null));
            services.RegisterSingleton(c => new SpellLook(world, c.Resolve<SpellTargets>(), c.Resolve<WorldMaterials>()));
            services.RegisterSingleton(c => new SpellPictures(world, c.Resolve<Hazards>(), null, c.Resolve<GameTables>(), null));
            services.RegisterSingleton(c => new SpellEffects(world, c.Resolve<SpellTargets>(), c.Resolve<SpellPictures>(), c.Resolve<SpellLook>(),
                c.Resolve<ScriptEffects>(), c.Resolve<GameTexts>(), c.Resolve<GameTables>(), c.Resolve<HudMessages>(), c.Resolve<ProtoLibrary>(),
                c.Resolve<WorldAreas>(), c.Resolve<ItemRules>(), c.Resolve<Packs>(), null));
            services.RegisterSingleton(c => new SpellCasts(world, c.Resolve<SpellTargets>(), c.Resolve<SpellPictures>(), c.Resolve<SpellLook>(),
                c.Resolve<SpellEffects>(), null, null));
            services.RegisterSingleton(c => new WorldAreas(c.Resolve<GameTables>(), null));
            services.RegisterSingleton(c => new WorldTravel(world, c.Resolve<WorldAreas>(), c.Resolve<TownMapBook>(), new GameEvents(), c.Resolve<HudMessages>()));
            services.RegisterSingleton(c => new RandomEncounters(world, null, c.Resolve<GameTexts>(), c.Resolve<GameTables>(), new GameState(), c.Resolve<WorldTravel>()));
            services.RegisterSingleton(c => new Crafting(world, null, c.Resolve<ProtoLibrary>(), c.Resolve<ObjectArt>(), null, c.Resolve<Packs>()));
            services.RegisterSingleton(c => new ScriptEffects(null, c.Resolve<GameTables>(), null));
            services.RegisterSingleton(Serve(services, world.gameObject.AddComponent<CharacterCreation>()));
            services.RegisterSingleton(c => new ScriptHost(world, new LocalPlayer(), new GameState(), c.Resolve<HeroIdentity>(), c.Resolve<GameTexts>(),
                c.Resolve<GameTables>(), c.Resolve<HudMessages>(), c.Resolve<ProtoLibrary>(), c.Resolve<Packs>(), c.Resolve<Cutscenes>(),
                c.Resolve<ScriptEffects>(), null, null));
        }
    }
}
