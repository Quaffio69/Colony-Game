// The cut surface (see cap.gdshader) in the Dwarf Render look: tile tops at the view level, from the R8 tile texture.
shader_type spatial;
render_mode cull_back;

#include "res://addons/dwarf_render/shaders/dr_toon.gdshaderinc"
#include "res://shaders/tiles_dr.gdshaderinc"

// In square tiles of 2^tile_shift columns, a layer each, tiles_x to a row (CapTiles).
uniform sampler2DArray tiles : filter_nearest;
uniform int tile_shift = 9;
uniform int tiles_x = 1;
uniform vec2 map_size = vec2(1.0);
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
	t = clamp(t, 0, 63);
	float group = dr_cap_group[t];
	if (t == FOG_TILE) {
		vec3 a, g;
		dr_fog(v_world, vec3(0.0, 1.0, 0.0), dFdx(v_world.xz), dFdy(v_world.xz), TIME, a, g, group);
		ALBEDO = a;
		EMISSION = g;
	} else {
		ALBEDO = dr_tile_albedo(t, vec3(float(cell.x), level, float(cell.y)), v_world, vec3(0.0, 1.0, 0.0), true);
		EMISSION = dr_tile_glow(t, ALBEDO);
	}
	v_sky = 1.0;
	v_transl = 0.0;
	METALLIC = 0.0;
	SPECULAR = 0.0;
	ROUGHNESS = group / 127.0;
}
