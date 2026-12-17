// Roofs (CoverView), Dwarf Render look: sliced exactly at the view level like the terrain (a roof sits above its cell,
// so looking into a home at its own level hides it), patterned from world position in the builder's race style
// (roof_pattern).
shader_type spatial;
render_mode cull_disabled;

#include "res://shaders/reveal.gdshaderinc"
#include "res://shaders/roof_pattern.gdshaderinc"

#include "res://addons/dwarf_render/shaders/dr_toon.gdshaderinc"

uniform float cut_height = 100000.0;
uniform float roughness = 0.85;

varying vec3 v_world;
varying float v_reveal;

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	// Lifted away by the cell it covers (building reveal): UV2 is that cell's centre and UV.x its level (CoverView).
	float lift;
	v_reveal = reveal_amount(vec3(UV2.x, UV.x + 1.0, UV2.y), lift);
	VERTEX.y += lift;
}

void fragment() {
	if (v_world.y > cut_height + 0.002) {
		discard;
	}
	if (reveal_gone(v_reveal, FRAGCOORD.xy)) {
		discard;
	}
	vec3 glow;
	ALBEDO = roof_albedo(v_world, glow);
	EMISSION = glow;
	ROUGHNESS = 33.0 / 127.0; // glyph group: construction (GameLooks.Construction)
	METALLIC = 0.0;
	SPECULAR = 0.0;
	v_sky = 1.0;
	v_transl = 0.0;
}
