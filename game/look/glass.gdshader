shader_type spatial;
// Glass on cars, lamps and old windows: it mirrors the sky, and dust has settled on it, most along its lower edge and on panes that face up.
#include "res://look/air.gdshaderinc"
uniform sampler2D blend : filter_linear_mipmap, repeat_enable;
uniform vec3 dust : source_color = vec3(0.6, 0.5, 0.36);
varying vec3 place;
varying vec3 world;
varying vec3 world_way;

void vertex() {
	place = VERTEX;
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_way = normalize(mat3(MODEL_MATRIX) * NORMAL);
}

void fragment() {
	vec3 a = abs(normalize(world_way));
	vec2 uv = a.y > a.x && a.y > a.z ? place.xz : a.x > a.z ? place.zy : place.xy;
	vec4 broad = texture(blend, uv * 0.31 + 0.2), fine = texture(blend, uv * 1.7 + 0.6);
	float level = smoothstep(0.1, 0.9, world_way.y);
	float film = clamp(0.12 + 0.5 * smoothstep(0.4, 0.75, broad.r) + 0.3 * (fine.g - 0.5) + 0.35 * level, 0.03, 0.85);
	// Streaks where it has run down, on panes that stand.
	film *= mix(1.0, 0.72 + 0.5 * texture(blend, vec2(uv.x * 2.3, uv.y * 0.12)).a, 1.0 - level);
	vec2 air = sky_at(world, world_way);
	ALBEDO = mix(COLOR.rgb, dust * 0.85, film * 0.8);
	METALLIC = 0.75 * (1.0 - film);
	SPECULAR = 0.9;
	ROUGHNESS = mix(0.03, 0.8, film);
	AO = air.x;
	AO_LIGHT_AFFECT = 0.0;
	EMISSION = ALBEDO * sun_bounce * air.y;
}
