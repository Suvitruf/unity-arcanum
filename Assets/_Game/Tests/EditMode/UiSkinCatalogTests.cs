using System.Collections.Generic;
using Arcanum.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    /// <summary>Which prefab each skin runs with: its own, else the classic one, keyed by window type.</summary>
    public sealed class UiSkinCatalogTests
    {
        private readonly List<Object> _created = new List<Object>();
        private UiSkinCatalog _catalog;
        private UiSkinCatalog.SkinPrefabs _classic;
        private UiSkinCatalog.SkinPrefabs _modern;

        [SetUp]
        public void SetUp()
        {
            _catalog = ScriptableObject.CreateInstance<UiSkinCatalog>();
            _created.Add(_catalog);
            _classic = _catalog.Get(UiSkin.Classic);
            _modern = _catalog.Get(UiSkin.Modern);
            _classic.Hud = Prefab<InterfaceHud>("classic hud");
            _classic.Windows.Add(Prefab<InventoryWindow>("classic inventory"));
            _classic.Windows.Add(Prefab<LogbookWindow>("classic logbook"));
        }

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in _created) Object.DestroyImmediate(o);
            _created.Clear();
        }

        [Test]
        public void Defaults_ClassicIs800x600_ModernIs1920x1080()
        {
            Assert.AreEqual(new Vector2(800f, 600f), _classic.ReferenceResolution);
            Assert.AreEqual(new Vector2(1920f, 1080f), _modern.ReferenceResolution);
            Assert.AreNotSame(_classic, _modern);
        }

        [Test]
        public void EmptyModernSkin_FallsBackToClassicEverywhere()
        {
            UiSkinCatalog.Entry hud = _catalog.ResolveHud(UiSkin.Modern);
            Assert.AreSame(_classic.Hud, hud.Prefab);
            Assert.AreEqual(UiSkin.Classic, hud.Source);

            List<UiSkinCatalog.Entry> windows = _catalog.ResolveWindows(UiSkin.Modern);
            Assert.AreEqual(2, windows.Count);
            Assert.IsTrue(windows.TrueForAll(w => w.Source == UiSkin.Classic));
        }

        [Test]
        public void ModernPrefab_ReplacesTheClassicWindowOfTheSameType_Only()
        {
            GameObject modernInventory = Prefab<InventoryWindow>("modern inventory");
            _modern.Windows.Add(modernInventory);
            _modern.Hud = Prefab<InterfaceHud>("modern hud");

            Assert.AreEqual(UiSkin.Modern, _catalog.ResolveHud(UiSkin.Modern).Source);
            List<UiSkinCatalog.Entry> windows = _catalog.ResolveWindows(UiSkin.Modern);
            Assert.AreEqual(2, windows.Count);
            Assert.AreSame(modernInventory, windows[0].Prefab);
            Assert.AreEqual(UiSkin.Modern, windows[0].Source);
            Assert.AreSame(_classic.Windows[1], windows[1].Prefab);
            Assert.AreEqual(UiSkin.Classic, windows[1].Source);
        }

        [Test]
        public void ClassicSkin_NeverBorrowsModernPrefabs()
        {
            _modern.Hud = Prefab<InterfaceHud>("modern hud");
            _modern.Windows.Add(Prefab<InventoryWindow>("modern inventory"));
            _modern.Windows.Add(Prefab<WorldMapWindow>("modern-only world map"));

            Assert.AreSame(_classic.Hud, _catalog.ResolveHud(UiSkin.Classic).Prefab);
            List<UiSkinCatalog.Entry> windows = _catalog.ResolveWindows(UiSkin.Classic);
            Assert.AreEqual(2, windows.Count);
            Assert.IsTrue(windows.TrueForAll(w => w.Source == UiSkin.Classic));
        }

        private GameObject Prefab<T>(string name) where T : Component
        {
            var go = new GameObject(name);
            go.SetActive(false); // no Awake: these stand in for prefab assets
            go.AddComponent<T>();
            _created.Add(go);
            return go;
        }
    }
}
