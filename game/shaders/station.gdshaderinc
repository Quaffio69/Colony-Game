// Station models (Stations/StationBuilder.cs): every material slot rides on the vertices, so one shader draws them all.
//   COLOR   = linear albedo, opacity
//   CUSTOM0 = detail layer (-1 none), texture repeats per unit, roughness, metallic
//   CUSTOM1 = glow (emission x albedo), mapping (0 triplanar in model space, 1 by UV: a log's end grain, 2 falling water)
// Detail textures are greyscale and multiply the colour (art, spines, scrolls, data are coloured, on white).
// Sliced like the terrain and lifted by the building reveal, like the flora shader the old models used.
// Include after `shader_type` and `render_mode`; define CLEAR for the transparent variant (glass, liquids, water), and
// DR for the Dwarf Render look (station_dr, station_clear_dr): toon-lit, the glyph group in ROUGHNESS (GlyphAtlas: 5 prop).

#include "res://shaders/reveal.gdshaderinc"
#ifdef DR
#include "res://addons/dwarf_render/shaders/dr_toon.gdshaderinc"
uniform float object_id = 5.0;
#endif

uniform sampler2DArray detail : source_color, filter_linear_mipmap, repeat_enable;
uniform float cut_height = 100000.0;
// Metals keep some of their sheen without reflection probes to show them dark.
uniform float metal_scale = 0.45;

varying vec3 v_world;
varying vec3 v_obj;
varying vec3 v_objn;
varying vec4 v_m;
varying vec4 v_n;
varying float v_reveal;

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_obj = VERTEX;
	v_objn = NORMAL;
	v_m = CUSTOM0;
	v_n = CUSTOM1;
	float lift;
	v_reveal = reveal_amount(MODEL_MATRIX[3].xyz, lift);
	if (lift > 0.0) {
		VERTEX += inverse(mat3(MODEL_MATRIX)) * vec3(0.0, lift, 0.0);
	}
}

vec4 triplanar(float layer, vec3 p, vec3 n, float den) {
	vec3 w = pow(abs(n), vec3(4.0));
	w /= max(w.x + w.y + w.z, 1e-4);
	return texture(detail, vec3(p.zy * den, layer)) * w.x
		+ texture(detail, vec3(p.xz * den, layer)) * w.y
		+ texture(detail, vec3(p.xy * den, layer)) * w.z;
}

void fragment() {
	if (v_world.y > cut_height + 0.95 || reveal_gone(v_reveal, FRAGCOORD.xy)) {
		discard;
	}
	float mode = v_n.y;
	vec4 tex = vec4(1.0);
	if (v_m.x >= 0.0) {
		if (mode < 0.5) {
			tex = triplanar(v_m.x, v_obj, v_objn, v_m.y);
		} else {
			vec2 uv = UV;
			if (mode > 1.5) {
				uv.y -= TIME * 1.6;
			}
			tex = texture(detail, vec3(uv, v_m.x));
		}
	}
	vec3 albedo = COLOR.rgb * tex.rgb;
	if (mode > 1.5) {
		ALBEDO = vec3(0.0);
		EMISSION = albedo;
	} else {
		ALBEDO = albedo;
		EMISSION = albedo * v_n.x;
	}
#ifdef DR
	ROUGHNESS = object_id / 127.0;
	METALLIC = 0.0;
	SPECULAR = 0.0;
	v_sky = 1.0;
	v_transl = 0.0;
#else
	ROUGHNESS = v_m.z;
	METALLIC = v_m.w * metal_scale;
#endif
#ifdef CLEAR
	ALPHA = mode > 1.5 ? COLOR.a * tex.a : COLOR.a;
#endif
}
