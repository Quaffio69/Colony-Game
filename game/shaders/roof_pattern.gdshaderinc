// The roof pattern (roof.gdshader, roof_dr.gdshader), from world position: courses running level round the slopes, a
// dark line under each course and joints between pieces, each piece shaded a little differently. `course` is courses
// per level of height; `joints` how many pieces per tile along a course. `style` lays them in a race's way (CoverView,
// RaceLooks): 0 dwarves, staggered heavy courses with every fourth a dark band; 1 aliens, smooth wide panels with thin
// lit seams; 2 kaijin, straight columns of round tiles (rolled ridges, no stagger).

uniform vec3 albedo : source_color = vec3(0.6, 0.3, 0.2);
uniform float course = 7.0;
uniform float joints = 3.0;
uniform int style = 0;
uniform vec3 seam : source_color = vec3(0.43, 0.95, 1.0);
uniform vec3 band : source_color = vec3(0.33, 0.22, 0.14);

float roof_hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

// The roof's colour at a world position, and what of it glows.
vec3 roof_albedo(vec3 w, out vec3 glow) {
	glow = vec3(0.0);
	if (style == 1) {
		// Panels: two to a level of height, a quarter as many joints; a lit seam along every second course.
		float rows = w.y * course * 0.35;
		float row = floor(rows);
		float along = (w.x + w.z) * max(joints * 0.5, 1.0);
		float piece = floor(along);
		float line = step(0.965, fract(rows)) + step(0.97, fract(along));
		float shade = 0.92 + 0.08 * roof_hash(vec2(row, piece));
		vec3 c = mix(albedo, vec3(0.9), 0.18) * shade * (1.0 - 0.35 * min(line, 1.0));
		if (mod(row, 2.0) < 1.0 && fract(rows) > 0.965) {
			glow = seam * 0.9;
			c = seam;
		}
		return c;
	}
	float rows = w.y * course;
	float row = floor(rows);
	if (style == 2) {
		// Round tiles in straight columns: each rolls from dark at its sides to light on its crown.
		float along = (w.x + w.z) * joints * 1.5;
		float piece = floor(along);
		float roll = sin(3.14159 * fract(along));
		float under = smoothstep(0.0, 0.18, fract(rows));
		float shade = 0.86 + 0.14 * roof_hash(vec2(row, piece));
		return albedo * shade * mix(0.55, 1.0, roll) * mix(0.7, 1.0, under);
	}
	float along = (w.x + w.z) * joints + row * 0.5; // staggered from course to course
	float piece = floor(along);
	float under = smoothstep(0.0, 0.14, fract(rows));                 // shadow line along each course's lower edge
	float joint = 1.0 - 0.3 * step(0.93, fract(along));               // a thin dark joint between pieces
	float shade = 0.82 + 0.18 * roof_hash(vec2(row, piece));
	vec3 c = albedo * shade * mix(0.62, 1.0, under) * joint;
	if (style == 0 && mod(row, 4.0) < 1.0) {
		c = mix(c, band * shade, 0.55); // a heavy dark course every fourth
	}
	return c;
}
