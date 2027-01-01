shader_type spatial;
// A dusty window with a made-up room behind it: the line of sight is followed into a box, so the room shifts as the viewer walks past.
// UV runs over the glass, in metres from its lower left corner; vertex color holds its width and height over 4, and whether its lamp may be lit.
#include "res://look/air.gdshaderinc"
uniform sampler2D blend : filter_linear_mipmap, repeat_enable;
uniform vec3 dust : source_color = vec3(0.6, 0.5, 0.36);
uniform float lamps = 0.0;
varying vec3 world;
varying vec3 right;
varying vec3 way;
varying float luck;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	way = normalize(mat3(MODEL_MATRIX) * NORMAL);
	right = normalize(cross(vec3(0, 1, 0), way));
	vec3 o = MODEL_MATRIX[3].xyz;
	luck = fract(sin(dot(floor(o * 2.0 + 0.5), vec3(12.9, 78.2, 37.7))) * 4375.5);
}

void fragment() {
	vec2 size = COLOR.rg * 4.0;
	vec3 eye = normalize(world - CAMERA_POSITION_WORLD);
	vec3 into = vec3(dot(eye, right), eye.y, -dot(eye, way));
	// The room is wider than the window and its floor lies lower.
	float deep = 2.6 + luck * 2.0;
	vec3 lo = vec3(-1.1 - luck, -0.95, 0.0), hi = vec3(size.x + 1.5 - luck * 0.8, size.y + 0.55, deep), p = vec3(UV.x, UV.y, 0.0);
	vec3 wallward = mix(lo, hi, step(0.0, into));
	vec3 t3 = (wallward - p) / (into + vec3(1e-5) * (step(0.0, into) * 2.0 - 1.0));
	float t = min(t3.x, min(t3.y, t3.z));
	vec3 hit = p + into * t;
	float l2 = fract(luck * 17.3), l3 = fract(luck * 71.9);
	vec3 paint = mix(vec3(0.34, 0.27, 0.19), vec3(0.17, 0.24, 0.23), l2);
	vec3 room = paint;
	if (t == t3.y) room = into.y < 0.0 ? vec3(0.16, 0.11, 0.075) : paint * 1.15;
	else if (t == t3.z) {
		// A cupboard, a door or a picture on the far wall.
		vec2 q = hit.xy - vec2(size.x * l3, lo.y);
		if (abs(q.x) < 0.5 && q.y < 1.9) room = mix(vec3(0.1, 0.062, 0.035), vec3(0.02), step(0.5, l2));
	}
	room *= 0.35 + 0.65 * smoothstep(0.0, 0.6, min(hit.y - lo.y, 1.0) * 0.6 + 0.2);
	float lit = lamps * step(0.72, fract(luck * 41.7));
	float light = mix(0.1 * exp(-hit.z * 0.55) + 0.012, 0.0, lit);
	vec3 glow = room * lit * vec3(1.0, 0.56, 0.24) * 2.6 / (0.5 + 0.35 * dot(hit - vec3(size.x * 0.5, hi.y - 0.3, deep * 0.5), hit - vec3(size.x * 0.5, hi.y - 0.3, deep * 0.5)));
	// Curtains hang just behind some panes.
	float cloth = step(0.42, l3), edge = mix(0.12, 0.62, l2) * size.x * 0.5;
	float fold = 0.72 + 0.28 * sin(p.x * 46.0 + sin(p.x * 13.0) * 2.0);
	vec2 behind = UV + into.xy / max(into.z, 0.05) * 0.09;
	if (cloth > 0.5 && (behind.x < edge || behind.x > size.x - edge)) { room = mix(vec3(0.42, 0.36, 0.28), vec3(0.34, 0.15, 0.1), step(0.6, fract(luck * 7.7))) * fold; light = 0.22; glow = room * lit * vec3(1.0, 0.6, 0.3) * 0.6; }
	vec4 dirt = texture(blend, world.xy / 1.3 + world.zz * 0.3), fine = texture(blend, world.zy * 1.1 + world.xx);
	float film = clamp(0.1 + 0.38 * smoothstep(0.35, 0.8, dirt.g) + 0.4 * (1.0 - smoothstep(0.0, 0.25, UV.y)) * dirt.r, 0.0, 0.8);
	vec2 air = sky_at(world, way);
	ALBEDO = mix(vec3(0.015), dust * 0.8, film);
	EMISSION = (room * light * (air.x + air.y) + glow) * (1.0 - film * 0.7);
	AO = max(air.x, 0.25);
	ROUGHNESS = mix(0.05, 0.75, film * 0.9);
	NORMAL = normalize(NORMAL + (fine.rgb - 0.5) * 0.02);
	SPECULAR = 0.75;
}
