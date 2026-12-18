// =====================================================================
// Dwarf Render — low-res post pass (port of the diorama's post-fs).
// Lives on a full-screen QuadMesh that DwarfRenderer puts in front of the
// render camera inside the low-res SubViewport. Runs once per ART pixel:
//   outlines -> fog -> watercolour edges -> grade -> duotone -> hatching
//   -> grain -> ordered dither -> palette snap (3D lookup texture).
// Colours are processed in display (sRGB) space, like the prototype, and
// converted back to linear at the end (keep the camera's tonemap = Linear).
// Requires the Forward+ renderer (normal-roughness buffer).
// =====================================================================
shader_type spatial;
render_mode unshaded, depth_draw_never, depth_test_disabled, cull_disabled, fog_disabled, shadows_disabled;

uniform sampler2D screen_tex : hint_screen_texture, filter_nearest, repeat_disable;
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
uniform sampler2D nr_tex : hint_normal_roughness_texture, filter_nearest, repeat_disable;
uniform sampler3D palette_lut : filter_nearest, repeat_disable;

uniform bool reverse_z = true;          // Godot 4.3+ uses reverse Z (sky depth = 0). Set false on 4.2.
uniform float texel_world = 0.1;        // ortho: world units per art pixel; perspective: per pixel per unit depth
uniform float is_ortho = 1.0;
uniform vec2 dither_offset = vec2(0.0); // whole-texel camera offset (keeps dither/hatching locked to the world)

uniform bool outline_on = true;
uniform float outline_outer = 0.75;
uniform float outline_inner = -0.35;    // <0 highlight crease, >0 ink crease
uniform float depth_threshold = 0.6;
uniform float normal_threshold = 0.35;
uniform float outline_width = 1.0;      // 1 or 2 art pixels
uniform vec3 outline_color = vec3(0.169, 0.102, 0.086);
uniform float foliage_outline = 1.0;    // 0 none, 1 canopy silhouette only, 2 every clump

uniform float sat = 1.15;
uniform float contrast = 1.05;
uniform float bright = 1.0;
uniform float fog_amount = 0.0;
uniform float fog_ref = 90.0;           // distance camera -> focus point
uniform vec3 fog_color = vec3(0.9, 0.82, 0.64);   // sRGB
uniform float wobble = 0.0;
uniform float edge_darken = 0.0;
uniform float hatch = 0.0;
uniform vec3 paper = vec3(0.937, 0.894, 0.784);
uniform float tone_mix = 0.0;
uniform vec3 tone_a = vec3(0.16, 0.12, 0.10);
uniform vec3 tone_b = vec3(0.94, 0.88, 0.75);
uniform float grain = 0.0;
uniform float grain_anim = 0.0;
uniform bool palette_on = true;
uniform float dither_amount = 0.35;
uniform float bayer_size = 4.0;
uniform float dither_spread = 0.19;

// Clear water (the game's WaterView): per map column (x, z), the top of its water and the bottom of the flooded spaces
// under it (RG, levels = world y; the top is the real one, which may stand above the cut). Seen from above, the water
// is a surface tinting what lies under it by its depth (refracted by its ripples). Seen through the slice (its top
// reaches water_cut) the viewer is under water: clear near the cut, darkening with depth, caustics and bubbles.
// Kept in 256x256 tiles, a layer each (WaterTiles): water_pages holds each tile's layer + 1 (0 = none).
uniform sampler2DArray water_cols : filter_nearest, repeat_disable;
uniform sampler2D water_pages : filter_nearest, repeat_disable;
uniform bool water_on = false;
uniform vec2 water_map = vec2(1.0);
uniform float water_see = 20.0;
uniform float water_cut = 1e6;   // world y of the view cut: water whose top reaches it is seen through the slice
uniform float water_clear = 10.0; // through the slice: plainly seen this many levels down, dark by about 2.5x it
uniform vec3 water_shallow = vec3(0.30, 0.60, 0.72); // sRGB
uniform vec3 water_deep = vec3(0.25, 0.39, 0.51); // the palette's darkest blue is about this: darker snaps to its near-black
uniform vec3 water_lit = vec3(-1.0); // linear: the far blocks' water as lit now (DwarfRenderer.WaterAlbedo); < 0: water_shallow

void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);           // full-screen quad (QuadMesh size 2x2)
}

float hash2(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float vnoise(vec2 p) {
	vec2 i = floor(p), f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash2(i), hash2(i + vec2(1, 0)), f.x), mix(hash2(i + vec2(0, 1)), hash2(i + 1.0), f.x), f.y);
}
float bayer2(vec2 a) { a = floor(a); return fract(dot(a, vec2(0.5, a.y * 0.75))); }
float bayer4(vec2 a) { return bayer2(0.5 * a) * 0.25 + bayer2(a); }
float bayer8(vec2 a) { return bayer4(0.5 * a) * 0.25 + bayer2(a); }
vec3 lin_to_srgb(vec3 c) { c = max(c, vec3(0.0)); return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c)); }
vec3 srgb_to_lin(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c)); }

float raw_depth(vec2 uv) { return texture(depth_tex, uv).r; }
bool is_sky(float d) { return reverse_z ? d <= 1e-7 : d >= 0.9999999; }
float lin_depth(float d, vec2 uv, mat4 inv_proj) {
	vec4 v = inv_proj * vec4(uv * 2.0 - 1.0, d, 1.0);
	return -v.z / v.w;
}
// Object id from the roughness channel (Godot packs roughness into 7 bits).
// Godot 4.7 stores roughness as is (static) or as 1 - roughness (dynamic objects) in the alpha: ids 0..63 decode exactly.
// (The kit first assumed the older 7-bit packing, which read every id as twice its value.)
float obj_id(float a) { if (a > 0.5) a = 1.0 - a; return floor(a * 127.0 + 0.5); }
bool is_fol(float a) { float id = obj_id(a); return id >= 0.5 && id <= 4.5; }
bool is_mist(float a) { return abs(obj_id(a) - 11.0) < 0.5; } // GlyphAtlas.Mist: dithered haze, never inked

float outer_axis(float d, float da, float db, float thr) {
	bool farther = (da - d > thr) || (db - d > thr);
	return (farther && (da + db - 2.0 * d) > thr) ? 1.0 : 0.0;
}
float crease(float d, vec3 n, float dn, vec3 nn, float thr) {
	if (abs(dn - d) > thr || dot(n - nn, vec3(0.31, 1.0, 0.17)) <= 0.02) return 0.0;
	return 1.0 - dot(n, nn);
}

void fragment() {
	vec2 px = 1.0 / VIEWPORT_SIZE;
	vec2 uv = SCREEN_UV;
	vec2 wp = floor(uv * VIEWPORT_SIZE) + dither_offset;
	vec2 cuv = uv;
	if (wobble > 0.0) {
		vec2 w = vec2(vnoise(wp * 0.21), vnoise(wp * 0.21 + 17.3)) * 2.0 - 1.0;
		cuv += w * wobble * px;
	}
	vec3 col = lin_to_srgb(texture(screen_tex, cuv).rgb);
	float dC = raw_depth(uv);
	bool sky = is_sky(dC);
	mat4 ip = INV_PROJECTION_MATRIX;
	mat3 v2w = mat3(INV_VIEW_MATRIX);
	bool hazy = !sky && is_mist(texture(nr_tex, uv).a); // mist pixels: no inking, no edge darkening

	// --- Under the water: tinted by depth, deep things only silhouettes ---
	float under = 0.0; // how deep under water this pixel lies (0..1 of water_see): its outlines fade into the water
	vec3 water_ink = water_deep * 0.85; // outlines under water fade toward it
	if (water_on && !sky) {
		vec4 vp = ip * vec4(uv * 2.0 - 1.0, dC, 1.0);
		vp /= vp.w;
		vec3 wpos = (INV_VIEW_MATRIX * vec4(vp.xyz, 1.0)).xyz;
		vec3 wn = normalize(v2w * (texture(nr_tex, uv).xyz * 2.0 - 1.0));
		vec2 cell = floor(wpos.xz + wn.xz * 0.05); // a wall's face belongs to the column it faces
		if (cell.x >= 0.0 && cell.y >= 0.0 && cell.x < water_map.x && cell.y < water_map.y) {
			ivec2 ic = ivec2(cell);
			int layer = int(texelFetch(water_pages, ic >> ivec2(8), 0).r * 255.0 + 0.5) - 1;
			vec2 tb = layer < 0 ? vec2(0.0) : texelFetch(water_cols, ivec3(ic & ivec2(255), layer), 0).rg;
			float top = min(tb.x, water_cut); // the map keeps the real top: above the cut it is sliced away
			if (tb.x > 0.0 && wpos.y < top - 0.03 && wpos.y > tb.y - 0.15) {
				float depth = top - wpos.y;
				float k = clamp(depth / water_see, 0.0, 1.0);
				float lum = dot(col, vec3(0.299, 0.587, 0.114));
				// The water's own colour: the far blocks' water as lit now (water_lit), so near and far water match.
				vec3 wc = water_lit.r >= 0.0 ? lin_to_srgb(water_lit) : water_shallow;
				// Where the view ray crosses the surface: its ripples and glints sit on the surface, not on the floor
				// (they slide over what lies beneath as the camera moves, as a surface does).
				vec3 ray = normalize(v2w * (is_ortho > 0.5 ? vec3(0.0, 0.0, -1.0) : vp.xyz));
				float tw = is_ortho > 0.5 ? texel_world : lin_depth(dC, uv, ip) * texel_world;
				if (tb.x > water_cut - 0.3) {
					// Seen through the slice: the viewer is in the water, not over it, so there is no surface. Near the
					// cut things keep their own colours; deeper they turn to blue shades of themselves (their brightness
					// kept, so shapes and silhouettes read: about water_clear levels down still plain), then darken
					// toward the deepest blue and, past ~2.5x water_clear, the dark. A murky grey mix of floor and
					// water would snap to the palette's near-black, so the colour stays on the water's blue ramp.
					// The deeper the cut lies under the real surface the less light reaches it; near the real surface
					// caustics play over the floors; bubbles rise.
					float below = max(tb.x - water_cut, 0.0);
					float sun = mix(1.0, 0.7, smoothstep(0.0, 48.0, below));
					// Ordered dither between the steps (world-locked like the palette's), never a blend: each art pixel is
					// its own colour, a blue shade of it, the deepest blue or the dark.
					float lum2 = dot(col, vec3(0.299, 0.587, 0.114));
					float blue = pow(clamp((depth - 1.0) / (water_clear * 2.2), 0.0, 1.0), 1.3); // ~1/3 of the pixels at water_clear
					float dark = smoothstep(water_clear * 1.4, water_clear * 2.8, depth);
					float abyss = smoothstep(water_clear * 2.6, water_clear * 4.0, depth);
					vec3 body = wc * (0.8 + 0.5 * lum2);
					vec3 dim = mix(water_deep, body, 0.2);
					float t = bayer4(wp + vec2(2.0, 1.0)) + 0.03;
					vec3 c = mix(col, body, 0.15 * smoothstep(0.0, 3.0, depth));
					if (t < blue) c = body;
					if (t < dark) c = dim;
					if (t < abyss) c = water_deep * 0.45;
					c *= sun;

					float caust_k = (1.0 - smoothstep(2.0, 14.0, depth + below)) * smoothstep(0.4, 0.9, wn.y);
					if (caust_k > 0.0) {
						vec2 cp = wpos.xz * 0.8;
						float n1 = vnoise(cp + vec2(TIME * 0.35, TIME * 0.21));
						float n2 = vnoise(cp * 1.37 - vec2(TIME * 0.27, -TIME * 0.31));
						float caust = pow(1.0 - abs(n1 - n2), 8.0);
						c += min(wc * 1.3 + 0.1, vec3(1.0)) * caust * caust_k * 0.32;
					}
					float fog = max(blue * 0.6, dark); // how far this lies into the water: its outlines fade with it
					vec3 deep = wc * 0.6 * sun;
					// Bubbles: a few slabs of water under the cut, each a grid of cells, some holding a bubble that rises
					// through its slab (drifting a little), fading in and popping out. A bubble shows where the view ray
					// passes it before reaching the floor.
					float bsize = max(0.1, tw * 1.3);
					vec3 bub = min(wc * 1.55 + 0.05, vec3(1.0)) * sun; // lit as the water is: no glow at night
					for (int i = 0; i < 4; i++) {
						float h = top - 2.2 * float(i + 1);
						if (h + 2.2 < wpos.y) break;
						vec2 q = wpos.xz - ray.xz * ((h - wpos.y) / max(-ray.y, 0.15));
						vec2 qc = floor(q / 2.5);
						for (int cy = -1; cy <= 1; cy++)
						for (int cx = -1; cx <= 1; cx++) {
							vec2 cell2 = qc + vec2(float(cx), float(cy)) + float(i) * 17.0;
							float hb = hash2(cell2);
							if (hb > 0.08) continue;
							float ph = hash2(cell2 + 5.3), sp2 = 0.25 + 0.35 * hash2(cell2 + 9.1);
							float life = fract(TIME * sp2 / 2.2 + ph);
							float u = life * 2.2, y = h + u;
							if (y < wpos.y + 0.05 || y > top - 0.05) continue;
							vec2 bc = (cell2 - float(i) * 17.0 + vec2(hash2(cell2 + 1.7), hash2(cell2 + 3.9))) * 2.5;
							bc += vec2(sin(TIME * 1.7 + ph * 6.28), cos(TIME * 1.3 + ph * 9.0)) * 0.12;
							vec2 rq = q - ray.xz * (u / max(-ray.y, 0.15));
							vec3 v = vec3(bc.x - rq.x, 0.0, bc.y - rq.y);
							float dist = length(v - ray * dot(v, ray));
							float a = (1.0 - smoothstep(bsize * 0.6, bsize, dist)) * smoothstep(0.0, 0.12, life) * (1.0 - smoothstep(0.85, 1.0, life));
							a *= 0.85 * (1.0 - smoothstep(4.0, 10.0, top - y));
							c = mix(c, bub, a);
						}
					}
					col = c;
					under = smoothstep(0.25, 0.9, fog);
					water_ink = deep * 0.8;
				} else {
				vec2 sp = wpos.xz - ray.xz * (depth / max(-ray.y, 0.15));
				vec2 rp = sp * 0.9 + vec2(TIME * 0.3, TIME * 0.17);
				float ripple = vnoise(rp) * 0.6 + vnoise(rp * 2.3 - vec2(TIME * 0.21, 0.0)) * 0.4;
				float glint = smoothstep(0.80, 0.9, vnoise(sp * vec2(0.55, 1.6) + vec2(TIME * 0.12, -TIME * 0.05)));
				// Refraction: the ripples bend what lies beneath, more through deeper water (up to ~1.5 art pixels).
				// The bent sample is kept only if it lies behind the surface (never the bank in front of the water).
				vec2 bend = (vec2(vnoise(rp * 1.7 + 3.1), vnoise(rp * 1.7 + 9.7)) - 0.5) * 3.0 * smoothstep(0.1, 2.5, depth);
				vec2 ruv = uv + floor(bend + 0.5) * px;
				float rd = raw_depth(ruv);
				if (!is_sky(rd) && lin_depth(rd, ruv, ip) > lin_depth(dC, uv, ip) - depth / max(-ray.y, 0.15) + 0.1) {
					col = lin_to_srgb(texture(screen_tex, ruv).rgb);
					lum = dot(col, vec3(0.299, 0.587, 0.114));
				}
				// A surface first: even an inch of water is its own blue. What lies beneath shows through as brightness (a
				// lighter blue over sand, darker over rock: its shapes and silhouettes, never a grey mix of floor and water),
				// with a little of its own colour in the shallows, fading by half of water_see.
				float shallows = 1.0 - smoothstep(0.0, 0.5, k);
				float cover = 0.84 + 0.16 * (1.0 - shallows);
				vec3 body = wc * (0.86 + 0.42 * lum * mix(0.6, 1.0, shallows));
				vec3 seen = mix(col, body, cover);
				seen *= 0.95 + 0.1 * ripple;
				seen = mix(seen, min(wc * 1.45 + 0.08, vec3(1.0)), glint * 0.55);
				// The waterline: a pale rim where the surface meets the bank.
				seen = mix(seen, min(wc * 1.3 + 0.06, vec3(1.0)), (1.0 - smoothstep(0.03, 0.3, depth)) * 0.5);
				col = seen;
				under = max(k, 0.55);
				water_ink = wc * 0.7;
				}
			}
		}
	}

	if (fog_amount > 0.0 && !sky) {
		float f = smoothstep(-32.0, 56.0, lin_depth(dC, uv, ip) - fog_ref);
		col = mix(col, fog_color, f * fog_amount);
	}
	if (edge_darken > 0.0 && !hazy) {
		vec3 avg = (lin_to_srgb(texture(screen_tex, cuv + vec2(px.x, 0.0)).rgb) + lin_to_srgb(texture(screen_tex, cuv - vec2(px.x, 0.0)).rgb) +
		            lin_to_srgb(texture(screen_tex, cuv + vec2(0.0, px.y)).rgb) + lin_to_srgb(texture(screen_tex, cuv - vec2(0.0, px.y)).rgb)) * 0.25;
		col *= 1.0 - edge_darken * 0.45 * smoothstep(0.04, 0.25, length(col - avg));
	}

	// --- Outlines (second-difference depth test; world normals; foliage-aware) ---
	if (outline_on && !sky && !hazy) {
		float d = lin_depth(dC, uv, ip);
		vec4 nC = texture(nr_tex, uv);
		vec3 n = normalize(v2w * (nC.xyz * 2.0 - 1.0));
		float tw = is_ortho > 0.5 ? texel_world : d * texel_world;
		float thr = depth_threshold * max(1.0, tw * 6.0);
		vec2 ox = vec2(px.x, 0.0), oy = vec2(0.0, px.y);
		bool fol = is_fol(nC.a);
		float d1R = lin_depth(raw_depth(uv + ox), uv + ox, ip), d1L = lin_depth(raw_depth(uv - ox), uv - ox, ip);
		float d1U = lin_depth(raw_depth(uv - oy), uv - oy, ip), d1D = lin_depth(raw_depth(uv + oy), uv + oy, ip);
		bool fol_sil = fol && foliage_outline < 1.5;
		bool want_crease = !fol && outline_inner != 0.0;
		vec4 qR = vec4(0.5), qL = vec4(0.5), qU = vec4(0.5), qD = vec4(0.5);
		if (want_crease || fol_sil) {
			qR = texture(nr_tex, uv + ox); qL = texture(nr_tex, uv - ox);
			qU = texture(nr_tex, uv - oy); qD = texture(nr_tex, uv + oy);
		}
		float inner = 0.0;
		if (want_crease) {
			inner = max(max(crease(d, n, d1R, normalize(v2w * (qR.xyz * 2.0 - 1.0)), thr), crease(d, n, d1L, normalize(v2w * (qL.xyz * 2.0 - 1.0)), thr)),
			            max(crease(d, n, d1U, normalize(v2w * (qU.xyz * 2.0 - 1.0)), thr), crease(d, n, d1D, normalize(v2w * (qD.xyz * 2.0 - 1.0)), thr)));
		}
		float outer = 0.0;
		for (int k = 1; k <= 2; k++) {
			if (float(k) > outline_width) break;
			vec2 kx = ox * float(k), ky = oy * float(k);
			float dR = k == 1 ? d1R : lin_depth(raw_depth(uv + kx), uv + kx, ip);
			float dL = k == 1 ? d1L : lin_depth(raw_depth(uv - kx), uv - kx, ip);
			float dU = k == 1 ? d1U : lin_depth(raw_depth(uv - ky), uv - ky, ip);
			float dD = k == 1 ? d1D : lin_depth(raw_depth(uv + ky), uv + ky, ip);
			if (fol_sil) {
				// Leaf-on-leaf depth jumps don't count, only leaves against terrain / sky.
				if (k == 1) {
					dR = is_fol(qR.a) ? d : dR; dL = is_fol(qL.a) ? d : dL; dU = is_fol(qU.a) ? d : dU; dD = is_fol(qD.a) ? d : dD;
				} else {
					dR = is_fol(texture(nr_tex, uv + kx).a) ? d : dR; dL = is_fol(texture(nr_tex, uv - kx).a) ? d : dL;
					dU = is_fol(texture(nr_tex, uv - ky).a) ? d : dU; dD = is_fol(texture(nr_tex, uv + ky).a) ? d : dD;
				}
			}
			outer = max(outer, max(outer_axis(d, dR, dL, thr), outer_axis(d, dU, dD, thr)));
		}
		float inner_fade = clamp(1.6 - tw * 4.0, 0.0, 1.0);
		if (fol) { inner = 0.0; if (foliage_outline < 0.5) outer = 0.0; }
		vec3 ink = mix(outline_color, water_ink, smoothstep(0.1, 0.7, under));
		if (outer > 0.5) {
			col = mix(col, ink, outline_outer);
		} else if (inner > normal_threshold) {
			float k = outline_inner * inner_fade;
			if (k >= 0.0) col = mix(col, ink, k);
			else col = mix(col, min(col * 1.5 + 0.06, vec3(1.0)), -k);
		}
	}

	// --- Grade ---
	col = (col - 0.5) * contrast + 0.5;
	col *= bright;
	float l = dot(col, vec3(0.299, 0.587, 0.114));
	col = clamp(mix(vec3(l), col, sat), 0.0, 1.0);

	if (tone_mix > 0.0) {
		float lt = dot(col, vec3(0.299, 0.587, 0.114));
		col = mix(col, mix(tone_a, tone_b, lt), tone_mix);
	}
	if (hatch > 0.0) {
		float lh = dot(col, vec3(0.299, 0.587, 0.114));
		float ink = 0.0;
		if (lh < 0.72 && mod(wp.x + wp.y, 4.0) < 1.0) ink = 1.0;
		if (lh < 0.48 && mod(wp.x - wp.y, 4.0) < 1.0) ink = 1.0;
		if (lh < 0.28 && mod(wp.y, 2.0) < 1.0) ink = 1.0;
		if (lh < 0.12) ink = 1.0;
		vec3 drawn = mix(paper, outline_color, ink);
		col = mix(col, drawn * mix(vec3(1.0), col / max(lh, 0.05), 0.15), hatch);
	}
	if (grain > 0.0) {
		vec2 gp = wp + (grain_anim > 0.5 ? floor(TIME * 12.0) * vec2(37.0, 91.0) : vec2(0.0));
		col = clamp(col + (hash2(gp) - 0.5) * grain * 0.22, 0.0, 1.0);
	}
	// --- Ordered dither + palette (one 3D lookup) ---
	if (palette_on) {
		float b = bayer_size < 3.0 ? bayer2(wp) : (bayer_size < 6.0 ? bayer4(wp) : bayer8(wp));
		b -= 0.5 * (1.0 - 1.0 / (bayer_size * bayer_size));
		// No dither on the sky: on a flat colour it is a dot grid, and the far view magnifies it.
		vec3 c = clamp(col + b * (sky ? 0.0 : dither_amount) * dither_spread, 0.0, 1.0);
		col = texture(palette_lut, c * (31.0 / 32.0) + 0.5 / 32.0).rgb;
	}
	ALBEDO = srgb_to_lin(col);
}
