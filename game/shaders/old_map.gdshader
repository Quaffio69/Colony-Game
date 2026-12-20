// The loading screen's map of the world as an old chart (MainMenu, WorldGenProgress.Chart): yellowed parchment, the
// coast in faded ink with ripples off it, rivers and lakes in a watery ink, the land's rise in contour lines and hatching
// on the slopes away from the light, woods as little tree marks. It shows the shape of the world, not what grows where.
// The texture (filtered, with mipmaps) is the chart's data: R height over the sea, G sea, B woods, A lake or river.
shader_type canvas_item;

uniform float seed = 0.0;

float hash(vec2 p) {
	p = fract(p * vec2(0.1031, 0.1030));
	p += dot(p, p.yx + 33.33);
	return fract((p.x + p.y) * p.x);
}

float vnoise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

// 1 on a line where v crosses the level, about w screen pixels wide.
float isoline(float v, float level, float w) {
	float fw = max(fwidth(v), 1e-4);
	return 1.0 - smoothstep(0.0, fw * w, abs(v - level));
}

void fragment() {
	vec2 uv = UV;
	vec2 tp = TEXTURE_PIXEL_SIZE;
	vec2 frag = FRAGCOORD.xy;
	vec4 d = texture(TEXTURE, uv);
	float sea = smoothstep(0.45, 0.55, d.g);
	float land = 1.0 - sea;
	float fresh = smoothstep(0.28, 0.5, d.a) * land;
	float elev = d.r;

	// The paper: blotches of age, grain, the odd stain, and edges browned with handling.
	vec2 np = uv * 9.0 + seed;
	float blot = vnoise(np) * 0.6 + vnoise(np * 3.1) * 0.4;
	vec3 paper = mix(vec3(0.80, 0.71, 0.51), vec3(0.91, 0.85, 0.68), blot);
	paper *= 0.96 + 0.06 * vnoise(frag * 0.7);
	paper = mix(paper, vec3(0.72, 0.58, 0.38), smoothstep(0.66, 0.82, vnoise(np * 0.6 + 4.7)) * 0.35);
	vec2 e = min(uv, 1.0 - uv);
	float edge = 1.0 - smoothstep(0.0, 0.09 + 0.03 * vnoise(uv * 23.0), min(e.x, e.y));
	paper = mix(paper, vec3(0.50, 0.33, 0.17), edge * 0.6);

	vec3 ink = vec3(0.30, 0.20, 0.12);
	vec3 water_ink = vec3(0.25, 0.33, 0.38);
	vec3 c = paper;

	// The sea: a faint wash, and ripple lines following the coast out (the coast blurred wider and wider).
	c = mix(c, c * vec3(0.85, 0.90, 0.90), sea);
	float r1 = textureLod(TEXTURE, uv, 1.5).g, r2 = textureLod(TEXTURE, uv, 2.6).g;
	float ripples = max(isoline(r1, 0.72, 1.1), isoline(r2, 0.78, 1.0) * 0.75) * sea;
	c = mix(c, water_ink, ripples * 0.45);

	// Over land: contour lines every so often, hatching where the ground faces away from the light (from the northwest).
	float ex = texture(TEXTURE, uv + vec2(tp.x, 0.0)).r - texture(TEXTURE, uv - vec2(tp.x, 0.0)).r;
	float ey = texture(TEXTURE, uv + vec2(0.0, tp.y)).r - texture(TEXTURE, uv - vec2(0.0, tp.y)).r;
	float shade = clamp((ex + ey) * 9.0, 0.0, 1.0);          // slopes down to the southeast are lit, the rest shaded
	float steep = clamp(length(vec2(ex, ey)) * 12.0, 0.0, 1.0);
	float hatch = step(fract((frag.x + frag.y) / 4.0), 0.32) * smoothstep(0.15, 0.6, shade * (0.4 + steep));
	float contours = 0.0;
	for (int k = 1; k <= 6; k++) contours = max(contours, isoline(elev, float(k) * 0.12, 0.8) * (k % 3 == 0 ? 1.0 : 0.55));
	float peaks = smoothstep(0.55, 0.75, elev);              // high ground: darker, denser hatching
	float cross = step(fract((frag.x - frag.y) / 4.0), 0.3) * peaks;
	c = mix(c, ink, land * (hatch * 0.38 + cross * 0.3 + contours * 0.3));

	// Woods: little tree marks, one in each 5-pixel square that is wooded (a dot crown on a stem).
	vec2 cell = floor(frag / 5.0);
	vec2 q = floor(frag - cell * 5.0) - floor(vec2(hash(cell), hash(cell + 7.0)) * 2.0); // the mark's own corner, jittered
	bool crown = q.x >= 0.0 && q.x <= 2.0 && q.y >= 0.0 && q.y <= 1.0;
	bool stem = q.x == 1.0 && q.y == 2.0;
	float tree = crown || stem ? 1.0 : 0.0;
	float wooded = smoothstep(0.35, 0.6, d.b) * step(0.25, hash(cell + 3.0)); // (not every square: a scatter)
	c = mix(c, mix(ink, vec3(0.24, 0.30, 0.16), 0.5), tree * wooded * land * 0.6);

	// Rivers and lakes in watery ink; the coast in a firm line.
	c = mix(c, mix(paper, water_ink, 0.55), fresh * 0.85);
	c = mix(c, water_ink, isoline(d.a, 0.4, 0.9) * land * 0.6);
	c = mix(c, ink, isoline(d.g, 0.5, 1.3) * 0.85);
	COLOR = vec4(c, 1.0);
}
