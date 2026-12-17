// Station billboards and particles (Stations/StationBuilder.cs, Sprites). Every corner of a quad sits at its anchor;
// UV2 is that corner's offset in world units, opened here to face the camera.
//   CUSTOM0 = kind (0 faces the camera: fx; 1 stands upright: painted props; 2 particle), flicker, seed
//   particles: CUSTOM1 = velocity, life; CUSTOM2 = sideways drift x, z, gravity, phase (0..1); CUSTOM3 = start, end size
// Flicker (HANDOFF §6): scale.y = 1 + f(0.12 sin(13t+s) + 0.08 sin(29t+2s)), scale.x = 1.5 - 0.5 scale.y, alpha x (0.85 + 0.15 sin(17t+s)).
// Particles (§7): at age a, offset + vel a + drift a - gravity a²/2 in Y; size lerps; alpha x sin(pi a / life).
// Include after `shader_type` and `render_mode` (which must have skip_vertex_transform); define CUT for alpha-tested props.

#include "res://shaders/reveal.gdshaderinc"

uniform sampler2D atlas : source_color, filter_linear_mipmap, repeat_disable;
uniform float cut_height = 100000.0;

varying float v_world_y;
varying float v_alpha;
varying float v_reveal;

void vertex() {
	vec3 anchor = VERTEX;
	vec2 corner = UV2;
	float alpha = COLOR.a;
	float kind = CUSTOM0.x;
	float seed = CUSTOM0.z;
	if (kind > 1.5) {
		float life = CUSTOM1.w;
		float a = mod(TIME + CUSTOM2.w * life, life);
		anchor += CUSTOM1.xyz * a + vec3(CUSTOM2.x, 0.0, CUSTOM2.y) * a;
		anchor.y -= 0.5 * CUSTOM2.z * a * a;
		corner *= mix(CUSTOM3.x, CUSTOM3.y, a / life);
		alpha *= sin(PI * a / life);
	} else if (CUSTOM0.y > 0.0) {
		float f = CUSTOM0.y;
		float sy = 1.0 + f * (0.12 * sin(13.0 * TIME + seed) + 0.08 * sin(29.0 * TIME + 2.0 * seed));
		corner *= vec2(1.5 - 0.5 * sy, sy);
		alpha *= 0.85 + 0.15 * sin(17.0 * TIME + seed);
	}
	float lift;
	v_reveal = reveal_amount(MODEL_MATRIX[3].xyz, lift);
	vec3 c = (MODELVIEW_MATRIX * vec4(anchor, 1.0)).xyz + (VIEW_MATRIX * vec4(0.0, lift, 0.0, 0.0)).xyz;
	float scale = length(MODEL_MATRIX[0].xyz);
	vec3 up = vec3(0.0, 1.0, 0.0);
	vec3 right = vec3(1.0, 0.0, 0.0);
	if (kind > 0.5 && kind < 1.5) {
		up = normalize((VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz);
		right = normalize(cross(c, up));
	}
	VERTEX = c + (right * corner.x + up * corner.y) * scale;
	NORMAL = vec3(0.0, 0.0, 1.0);
	v_world_y = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).y;
	v_alpha = alpha;
}

void fragment() {
	if (v_world_y > cut_height + 0.95 || reveal_gone(v_reveal, FRAGCOORD.xy)) {
		discard;
	}
	vec4 t = texture(atlas, UV);
	ALBEDO = t.rgb;
#ifdef CUT
	ALPHA = t.a * v_alpha;
	ALPHA_SCISSOR_THRESHOLD = 0.3;
#else
	ALPHA = t.a * v_alpha;
#endif
}
