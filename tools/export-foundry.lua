-- Run in Aseprite with Art/Foundry.aseprite open, or pass --script-param output=DIR in batch mode.
-- Native slice names, bounds and optional nine-patch centers are the only layout metadata.
local sprite = assert(app.activeSprite, "Open Art/Foundry.aseprite first")
local fs = app.fs
local output = app.params.output
if not output then
  assert(fs.fileName(sprite.filename) == "Foundry.aseprite" and
         fs.fileName(fs.filePath(sprite.filename)) == "Art", "Expected Art/Foundry.aseprite")
  output = fs.joinPath(fs.filePath(fs.filePath(sprite.filename)), "Assets", "_Game", "Art", "UI", "Modern", "Foundry")
end

assert(sprite.colorMode == ColorMode.RGB and #sprite.frames == 1, "Expected a single RGBA frame")
assert(sprite.width <= 2048 and sprite.height <= 2048, "Atlas exceeds the 2048 px import limit")
assert(#sprite.slices > 0, "The atlas has no named slices")

local padding = 2
local atlas = Image(sprite.spec)
atlas:drawSprite(sprite, 1)
local slices, names = {}, {}
for _, slice in ipairs(sprite.slices) do
  local name, rect, center = slice.name, slice.bounds, slice.center
  assert(name:match("^[a-z][a-z0-9%-]*$") and not names[name], "Invalid or duplicate slice: " .. name)
  names[name] = true
  local x, y, w, h = rect.x, rect.y, rect.width, rect.height
  assert(w > 0 and h > 0 and x >= padding and y >= padding and
         x + w + padding <= sprite.width and y + h + padding <= sprite.height,
         name .. " needs two pixels of outer padding")
  for _, other in ipairs(slices) do
    local r = other.bounds
    assert(x + w + 2 * padding <= r.x or r.x + r.width + 2 * padding <= x or
           y + h + 2 * padding <= r.y or r.y + r.height + 2 * padding <= y,
           "Overlapping slices or insufficient gutter: " .. name .. " / " .. other.name)
  end
  if center then
    assert(center.x >= 0 and center.y >= 0 and center.width > 0 and center.height > 0 and
           center.x + center.width <= w and center.y + center.height <= h,
           "Invalid nine-patch center: " .. name)
  end
  assert(not Image(atlas, rect):isEmpty(), "Empty or hidden slice: " .. name)
  table.insert(slices, slice)
end
table.sort(slices, function(a, b) return a.name < b.name end)

local lines = {}
local result = Image(sprite.spec)
for _, slice in ipairs(slices) do
  local r, c = slice.bounds, slice.center
  local x, y, w, h = r.x, r.y, r.width, r.height
  local left, top, right, bottom = 0, 0, 0, 0
  if c then
    left, top = c.x, c.y
    right, bottom = w - left - c.width, h - top - c.height
  end
  -- Copy only the named region. Extend its outer texels into a two-pixel gutter for bilinear sampling.
  result:drawImage(Image(atlas, r), Point(x, y))
  for i = 1, padding do
    for px = x, x + w - 1 do
      result:drawPixel(px, y - i, atlas:getPixel(px, y))
      result:drawPixel(px, y + h - 1 + i, atlas:getPixel(px, y + h - 1))
    end
  end
  for i = 1, padding do
    for py = y - padding, y + h - 1 + padding do
      result:drawPixel(x - i, py, result:getPixel(x, py))
      result:drawPixel(x + w - 1 + i, py, result:getPixel(x + w - 1, py))
    end
  end
  lines[#lines + 1] = string.format(
    '    {"name":"%s","x":%d,"y":%d,"w":%d,"h":%d,"left":%d,"right":%d,"top":%d,"bottom":%d}',
    slice.name, x, y, w, h, left, right, top, bottom)
end
local manifest = string.format('{\n  "version":1,\n  "width":%d,\n  "height":%d,\n  "sprites":[\n%s\n  ]\n}\n',
  sprite.width, sprite.height, table.concat(lines, ",\n"))

if not fs.isDirectory(output) then fs.makeAllDirectories(output) end
assert(result:saveAs(fs.joinPath(output, "foundry.png")), "Could not write atlas PNG")
local file = assert(io.open(fs.joinPath(output, "foundry.json"), "wb"))
assert(file:write(manifest))
assert(file:close())
print("Foundry exported " .. #lines .. " sprites to " .. output)
