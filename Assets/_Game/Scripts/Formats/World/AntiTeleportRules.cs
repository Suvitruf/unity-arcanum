using System;
using System.Collections.Generic;
using System.Globalization;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.World
{
    /// <summary>rules/antiteleport.mes: restricted maps and Chebyshev regions in overland coordinates.</summary>
    public sealed class AntiTeleportRules
    {
        private readonly HashSet<int> _maps = new HashSet<int>();
        private readonly List<(long x, long y, long radius)> _regions = new List<(long, long, long)>();
        private readonly bool _loaded;

        public AntiTeleportRules(MesFile mes)
        {
            _loaded = mes != null;
            if (mes == null) return;
            for (int key = 100; mes.Get(key) != null; key++)
            {
                string[] fields = mes.Get(key).Split(',');
                if (fields.Length < 3 || !Number(fields[0], out long x) || !Number(fields[1], out long y)
                    || !Number(fields[2], out long sectors)) continue;
                _regions.Add((x, y, sectors * 64));
            }
            for (int key = 1000; mes.Get(key) != null; key++)
                if (Number(mes.Get(key).Split(',')[0], out long map))
                    _maps.Add((int)(map > 5000 ? map - 4999 : map + 1));
        }

        /// <summary>Non-overland maps without an area cannot teleport when module rules are loaded.</summary>
        public bool Allows(int currentMap, bool hasOverlandOrigin, long sourceX, long sourceY,
            long? destinationX = null, long? destinationY = null)
        {
            if (!_loaded) return true;
            if (_maps.Contains(currentMap) || !hasOverlandOrigin) return false;
            foreach (var region in _regions)
            {
                if (Inside(sourceX, sourceY, region)) return false;
                if (destinationX.HasValue && destinationY.HasValue
                    && Inside(destinationX.Value, destinationY.Value, region)) return false;
            }
            return true;
        }

        private static bool Inside(long x, long y, (long x, long y, long radius) region)
            => Math.Max(Math.Abs(x - region.x), Math.Abs(y - region.y)) < region.radius;

        private static bool Number(string text, out long value)
            => long.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
}
