// The Dwarf Render look for our tiles (terrain_dr and cap_dr share it so the cut surface matches the terrain).
// Tile types index per-tile tables pushed by WorldView (GameLooks): base colour, glyph group; and rows of the kit's
// baked block-texture atlas (BlockLooks ids = TileType values). Needs dr_toon.gdshaderinc included first.

uniform sampler2D dr_atlas : filter_nearest, repeat_disable; // 3 columns (top, side, bottom) x one row per tile type
uniform float dr_tile_px = 8.0;
uniform float dr_tex_strength = 0.85;
uniform vec4 dr_palette[64];   // sRGB base colour; alpha < 1 glows (aetherite)
uniform float dr_group[64];     // glyph group per tile type (what ASCII draws)
uniform float dr_cap_group[64]; // ... on the cut surface (inside rock: cut-rock symbols, not mountains)

// t: tile type; cell: integer tile (Godot axes); world/n: position and face normal; on_cut: the view level's own tiles.
vec3 dr_tile_albedo(int t, vec3 cell, vec3 world, vec3 n, bool on_cut) {
	float jitter = 0.93 + 0.14 * dr_hash3(cell);
	vec3 albedo = dr_palette[t].rgb * jitter;
	if (dr_tex_strength > 0.0 && t != 61 && t != 63) {   // far-view woodland (61) and water (63): no block texture row
		vec3 an = abs(n);
		vec2 fuv; float face = 1.0;
		if (an.y >= an.x && an.y >= an.z) { fuv = world.xz; face = n.y > 0.0 ? 0.0 : 2.0; }
		else if (an.x >= an.z) { fuv = world.zy; }
		else { fuv = world.xy; }
		vec2 f = fract(fuv);
		if (face != 1.0) {                       // tops and bottoms turn a random quarter per tile
			float r = floor(dr_hash3(cell + 5.3) * 4.0);
			if (r == 1.0) f = vec2(f.y, 1.0 - f.x); else if (r == 2.0) f = 1.0 - f; else if (r == 3.0) f = vec2(1.0 - f.y, f.x);
		}
		f.y = 1.0 - f.y;                          // atlas rows are stored top-down
		ivec2 texel = ivec2(min(floor(f * dr_tile_px), vec2(dr_tile_px - 1.0)));
		ivec2 apx = ivec2(int(face * dr_tile_px), t * int(dr_tile_px)) + texel;
		vec3 tex = texelFetch(dr_atlas, apx, 0).rgb;
		albedo = mix(albedo, tex * mix(1.0, jitter, 0.5), dr_tex_strength);
	}
	if (on_cut) albedo = mix(albedo, vec3(1.0), 0.1); // the view level reads a touch lighter
	return dr_srgb_to_linear(clamp(albedo, 0.0, 1.0));
}

vec3 dr_tile_glow(int t, vec3 lin_albedo) {
	return lin_albedo * (1.0 - dr_palette[t].a) * 1.4;
}


// ---- The fog of war (FogOfWar, tile 60): an old map over unexplored land ------------------------------------------
// The board reads as yellowed parchment with symbols in faded ink, as big as the furthest zoom's ASCII (one per
// fog_glyph x fog_glyph tiles), as if that ASCII had been inked onto the map and left there. Next to explored land a
// symbol names the ground there (grass, sea, woods, mountain) in an ink tinted by it; further out a plain pattern. The
// paper is still (a map), darker where it meets explored land, and takes the hour's light: warm by day, amber at dusk,
// blue-grey by moonlight (fog_day, fog_dusk from the renderer's sun).

uniform sampler2D fog_tex : filter_nearest, repeat_disable;       // per 8x8 block: 0 explored, 1 unknown, 64 + tile: a hint
uniform sampler2D fog_glyphs : filter_nearest_mipmap, repeat_disable; // the kit's glyph atlas (64 x 2048)
uniform vec2 fog_blocks = vec2(1.0);
uniform float fog_glyph = 16.0;  // tiles per symbol
uniform float fog_group = 0.0;   // glyph group of the plain pattern
uniform float fog_day = 1.0;     // 0 night .. 1 full day
uniform float fog_dusk = 0.0;    // 0 .. 1: a low sun (morning and evening)

const int FOG_TILE = 60;

float fog_vnoise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = dr_hash3(vec3(i.x, 3.1, i.y)), b = dr_hash3(vec3(i.x + 1.0, 3.1, i.y));
	float c = dr_hash3(vec3(i.x, 3.1, i.y + 1.0)), d = dr_hash3(vec3(i.x + 1.0, 3.1, i.y + 1.0));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

// Whether the block at b is explored (1) or fog (0).
float fog_clear(ivec2 b) {
	b = clamp(b, ivec2(0), ivec2(fog_blocks) - 1);
	return texelFetch(fog_tex, b, 0).r < 0.5 / 255.0 ? 1.0 : 0.0;
}

// world/n: position and face normal; dx/dy: screen derivatives of world.xz; group: what the ASCII pass draws here.
void dr_fog(vec3 world, vec3 n, vec2 dx, vec2 dy, float time, out vec3 albedo, out vec3 glow, out float group) {
	vec2 p = world.xz / fog_glyph;
	vec2 gc = floor(p);
	ivec2 b = clamp(ivec2((gc + 0.5) * fog_glyph / 8.0), ivec2(0), ivec2(fog_blocks) - 1);
	float code = floor(texelFetch(fog_tex, b, 0).r * 255.0 + 0.5);
	bool hint = code >= 63.5;
	int rep = hint ? clamp(int(code - 64.0), 0, 63) : 0;
	float h = dr_hash3(vec3(gc.x + 0.37, 1.0, gc.y + 0.71));
	group = hint ? dr_group[rep] : fog_group;
	vec2 f = p - gc;
	vec2 atlas = vec2(64.0, 2048.0);
	vec2 uv = (vec2(floor(h * 8.0), 128.0 + group) * 8.0 + f * 8.0) / atlas;
	vec2 s = vec2(8.0 / fog_glyph) / atlas;
	float on = textureGrad(fog_glyphs, uv, dx * s, dy * s).r;

	// The paper: blotches of age, a finer grain, and the odd stain.
	vec2 w = world.xz;
	float blot = fog_vnoise(w / 37.0) * 0.6 + fog_vnoise(w / 11.0) * 0.4;
	float grain = fog_vnoise(w * 0.9);
	float stain = smoothstep(0.7, 0.85, fog_vnoise(w / 61.0 + 7.3));
	vec3 paper = mix(vec3(0.82, 0.75, 0.56), vec3(0.90, 0.85, 0.68), blot);
	paper *= 0.95 + 0.07 * grain;
	paper = mix(paper, vec3(0.74, 0.62, 0.42), stain * 0.3);
	// Darker towards explored land, like the edge of a sheet held to a candle.
	vec2 bp = w / 8.0;
	ivec2 bi = ivec2(floor(bp));
	float near = 0.0;
	for (int k = 0; k < 8; k++) {
		vec2 o = vec2(cos(float(k) * 0.785), sin(float(k) * 0.785)) * 1.6;
		near += fog_clear(ivec2(floor(bp + o)));
	}
	near = clamp(near / 3.0, 0.0, 1.0);
	paper = mix(paper, vec3(0.55, 0.38, 0.20), near * 0.35);

	// Faded ink: brown-black, tinted by the ground a hint names; the plain pattern fainter still.
	vec3 ink = vec3(0.30, 0.20, 0.12);
	float strength = 0.42;
	if (hint) {
		ink = mix(ink, dr_palette[rep].rgb * 0.6, 0.45);
		strength = 0.68;
	}
	strength *= 0.8 + 0.3 * fog_vnoise(w / 5.0 + 1.7); // the ink took unevenly
	if (abs(n.y) < 0.5) { on = 0.0; paper *= 0.78; } // the board's sides: plain, in shade
	vec3 c = mix(paper, ink, on * strength);

	// The hour's light: warm by day, amber when the sun is low, blue-grey and dim by night.
	vec3 dusk = c * vec3(1.05, 0.82, 0.62);
	vec3 night = vec3(dot(c, vec3(0.3, 0.5, 0.2))) * vec3(0.30, 0.34, 0.48);
	c = mix(c, dusk, fog_dusk * 0.7);
	c = mix(night, c, fog_day);
	c = dr_srgb_to_linear(clamp(c, 0.0, 1.0));
	albedo = c * 0.3;
	glow = c * 0.5;
}
