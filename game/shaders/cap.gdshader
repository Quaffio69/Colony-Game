// The cut surface of the view level: one big quad at height level + 1 that draws the top of every solid
// tile on the view level whose top is covered by the (sliced-away) tile above. Tile types come from a
// world-sized R8 texture, so changing level only re-uploads that texture.
shader_type spatial;
render_mode cull_back;

#include "res://shaders/tiles.gdshaderinc"

// In square tiles of 2^tile_shift columns, a layer each, tiles_x to a row (CapTiles).
uniform sampler2DArray tiles : filter_nearest;
uniform int tile_shift = 9;
uniform int tiles_x = 1;
uniform vec2 map_size = vec2(1.0);
uniform vec4 palette[64]; // rgb: sRGB tile colour; a < 1 glows (aetherite)
uniform float level;

varying vec3 v_world;

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	ivec2 cell = ivec2(floor(v_world.xz));
	if (cell.x < 0 || cell.y < 0 || cell.x >= int(map_size.x) || cell.y >= int(map_size.y)) {
		discard;
	}
	ivec2 tile = cell >> ivec2(tile_shift);
	int t = int(texelFetch(tiles, ivec3(cell & ivec2((1 << tile_shift) - 1), tile.y * tiles_x + tile.x), 0).r * 255.0 + 0.5);
	if (t == 0) {
		discard;
	}
	ALBEDO = tile_albedo(palette[t].rgb, vec3(float(cell.x), level, float(cell.y)), v_world, vec3(0.0, 1.0, 0.0), true);
	EMISSION = tile_glow(palette[t]);
	ROUGHNESS = 0.9;
}
