// Shadows on clear water (the styled look; a next pass of the water material, WaterView). Clear water's surface is
// left out of the opaque image and the post pass draws it from what lies beneath, so it could catch no shadow. This
// pass draws the top faces again, transparent, after the post pass (render priority over the post quad's): lit only
// to read the sun's shadow (ATTENUATION), it covers a world-locked ordered dither of the shadowed pixels with the water
// as lit by the ambient alone (water_shade, as the toon shades a face in shadow), snapped to the palette, so the
// shadow stays pixel art: about half the pixels in full shadow, fewer in the penumbra, none in sunlight or at night.
// Costs one more draw of the near water sections over the water's pixels at the art resolution; no extra meshes.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, ambient_light_disabled, specular_disabled, fog_disabled;

uniform float cut_height = 100000.0;
uniform vec3 water_shade = vec3(0.05, 0.12, 0.2); // linear
uniform sampler3D palette_lut : filter_nearest, repeat_disable;
uniform bool palette_on = false;
uniform vec2 dither_offset = vec2(0.0);
uniform float coverage = 0.5;

varying vec3 v_world;
varying float v_top;

float bayer2(vec2 a) { a = floor(a); return fract(dot(a, vec2(0.5, a.y * 0.75))); }
float bayer4(vec2 a) { return bayer2(0.5 * a) * 0.25 + bayer2(a); }
vec3 lin_to_srgb(vec3 c) { c = max(c, vec3(0.0)); return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c)); }
vec3 srgb_to_lin(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c)); }

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_top = step(0.5, (MODEL_MATRIX * vec4(NORMAL, 0.0)).y);
}

void fragment() {
	// Only open surfaces under the cut (the slice shows the water from inside: no surface there).
	if (v_top < 0.5 || v_world.y > cut_height - 0.02) discard;
	vec3 c = water_shade;
	if (palette_on) {
		vec3 s = clamp(lin_to_srgb(c), 0.0, 1.0);
		c = srgb_to_lin(texture(palette_lut, s * (31.0 / 32.0) + 0.5 / 32.0).rgb);
	}
	ALBEDO = vec3(0.0);
	EMISSION = c;
	ALPHA = 0.0;
}

void light() {
	if (LIGHT_IS_DIRECTIONAL) {
		// Only a sun that is up and bright throws a shadow worth drawing.
		float up = smoothstep(0.04, 0.25, dot(NORMAL, LIGHT));
		float strength = up * smoothstep(0.08, 0.4, dot(LIGHT_COLOR / PI, vec3(0.333)));
		float shade = (1.0 - ATTENUATION) * strength;
		float t = bayer4(FRAGCOORD.xy + dither_offset);
		ALPHA = max(ALPHA, step(t + 0.001, shade * coverage * 1.0625));
	}
}
