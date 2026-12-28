using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using Arcanum.Formats.Tiles;

namespace Arcanum.Formats.Art
{
    /// <summary>The picture of a thing by its art number, as a path in the archives: ground, buildings, scenery, containers,
    /// items, walls, doors and windows, roofs, creatures, traps. Without an install (a test) it finds only what needs no list of
    /// names, the clothed bodies of creatures.</summary>
    public sealed class ObjectArt
    {
        private readonly DatVirtualFileSystem _vfs;
        private readonly CritterArtResolver _critters = CritterArtResolver.Create();
        private SceneryArtResolver _scenery;
        private ContainerArtResolver _containers;
        private ItemArtResolver _items;
        private WallArtResolver _walls;
        private PortalArtResolver _portals;
        private RoofArtResolver _roofs;
        private MonsterArtResolver _monsters;
        private UniqueNpcArtResolver _uniqueNpcs;
        private EyeCandyArtResolver _eyeCandy;

        public ObjectArt(DatVirtualFileSystem vfs) => _vfs = vfs;

        /// <summary>The ground.</summary>
        public TileArtPathResolver Tiles { get; private set; }

        /// <summary>The large buildings that are stored with the ground. Null when the install has none.</summary>
        public FacadeArtResolver Facades { get; private set; }

        /// <summary>Reads the lists of names, and looks which pictures of creatures the install has.</summary>
        public void Read()
        {
            Tiles = TileArtPathResolver.FromMes(Names("art/tile/tilename.mes"));
            Facades = _vfs.Exists("art/facade/facadename.mes") ? FacadeArtResolver.FromMes(Names("art/facade/facadename.mes")) : null;
            _scenery = SceneryArtResolver.FromMes(Names("art/scenery/scenery.mes"));
            _containers = ContainerArtResolver.FromMes(Names("art/container/container.mes"));
            _items = new ItemArtResolver(Names("art/item/item_ground.mes"), Names("art/item/item_inven.mes"),
                Names("art/item/item_paper.mes"), Names("art/item/item_schematic.mes"));
            _walls = WallArtResolver.FromMes(Names("art/wall/wallname.mes"), Names("art/wall/structure.mes"));
            _portals = PortalArtResolver.FromMes(Names("art/portal/portal.mes"));
            _roofs = RoofArtResolver.FromMes(Names("art/roof/roofname.mes"));
            _monsters = MonsterArtResolver.FromMes(Names("art/monster/monster.mes"));
            _uniqueNpcs = UniqueNpcArtResolver.FromMes(Names("art/unique_npc/unique_npc.mes"));
            _eyeCandy = EyeCandyArtResolver.FromMes(Names("art/eye_candy/eye_candy.mes"));

            // name.c name_missing_art_init: which animations and weapons there are for each body, so that an armed creature
            // walks with the clip of one that has put its weapon away.
            MissingArtTable missing = MissingArtTable.Probe(_vfs.Exists, _critters, _monsters, _uniqueNpcs);
            _critters.MissingArt = missing;
            _monsters.MissingArt = missing;
            _uniqueNpcs.MissingArt = missing;
        }

        /// <summary>The picture of a thing as it lies or stands on the map, a creature in its pose at rest. Null when there is
        /// none of this number.</summary>
        public string Find(uint artId) => ArtId.Type(artId) switch
        {
            ArtId.TypeScenery => _scenery?.Resolve(artId),
            ArtId.TypeContainer => _containers?.Resolve(artId),
            ArtId.TypeItem => _items?.Resolve(artId),
            ArtId.TypeWall => _walls?.Resolve(artId),
            ArtId.TypePortal => _portals?.Resolve(artId),
            ArtId.TypeCritter => _critters.Resolve(artId, forceStand: true),
            ArtId.TypeMonster => _monsters?.Resolve(artId),
            ArtId.TypeUniqueNpc => _uniqueNpcs?.Resolve(artId),
            ArtId.TypeEyeCandy => _eyeCandy?.Resolve(artId),
            _ => null,
        };

        /// <summary>The clip of a creature, with the movement and the weapon that the number names. Null when the install has
        /// none.</summary>
        public string FindClip(uint artId)
        {
            string path = ArtId.Type(artId) switch
            {
                ArtId.TypeCritter => _critters.Resolve(artId),
                ArtId.TypeMonster => _monsters?.Resolve(artId, forceStand: false),
                ArtId.TypeUniqueNpc => _uniqueNpcs?.Resolve(artId, forceStand: false),
                _ => null,
            };
            return Has(path) ? path : null;
        }

        /// <summary>The picture of a roof.</summary>
        public string FindRoof(uint artId) => _roofs?.Resolve(artId);

        /// <summary>The install has a picture at this path.</summary>
        public bool Has(string path) => path != null && _vfs != null && _vfs.Exists(path);

        private MesFile Names(string path) => MesReader.Read(_vfs.ReadAllBytes(path));
    }
}
