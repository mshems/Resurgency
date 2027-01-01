shader_type spatial;
// Streets. Vertex color mixes asphalt (red), flagstones (green), setts (blue) and floor tiles (UV.x); what is left is packed sand. Alpha is drifted sand, UV.y how close to a wall.
#include "res://look/air.gdshaderinc"
uniform sampler2D road_c : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D road_n : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D flag_c : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D flag_n : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D sett_c : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D sett_n : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D sand_c : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D sand_n : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D grit_c : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D grit_n : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D tile_c : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D blend : filter_linear_mipmap, repeat_enable;
uniform sampler2D grime : filter_linear_mipmap, repeat_enable;
uniform vec3 dust : source_color = vec3(0.6, 0.5, 0.36);
uniform vec3 dye : source_color = vec3(1.0);
varying vec3 world;

void vertex() { world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }

void fragment() {
	vec2 uv = world.xz;
	vec4 broad = texture(blend, uv / 23.0), mid = texture(blend, uv / 7.1 + 0.3), close = texture(blend, uv / 1.9 + 0.6);
	vec4 marks = texture(grime, uv / 8.7 + 0.2);
	vec4 w = COLOR;
	// A hard layer ends in a ragged, broken edge.
	float ragged = (mid.r - 0.5) * 0.55 + (close.g - 0.5) * 0.35;
	float road = smoothstep(0.46, 0.5, w.r + ragged), flag = smoothstep(0.44, 0.48, w.g + ragged * 0.7), sett = smoothstep(0.44, 0.48, w.b + ragged * 0.7), tiled = smoothstep(0.45, 0.5, UV.x);
	vec4 sc = texture(sand_c, uv / 2.6), sn = texture(sand_n, uv / 2.6), gc = texture(grit_c, uv / 1.7), gn = texture(grit_n, uv / 1.7);
	float gritty = smoothstep(0.4, 0.62, mid.g * 0.6 + broad.r * 0.3 + gc.a * 0.2);
	vec3 sand = mix(sc.rgb, gc.rgb, gritty * 0.85) * dust * 2.15;
	vec3 sand_tone = sand * mix(0.82, 1.14, broad.b) * mix(0.9, 1.08, mid.b);
	vec3 base = sand_tone;
	vec4 n = mix(sn, gn, gritty * 0.85);
	float hard = 0.0, high = 0.5, shine = 0.0;
	if (road > 0.001) {
		vec4 c = texture(road_c, uv / 2.3), m = texture(road_n, uv / 2.3);
		vec3 tar = c.rgb * vec3(1.42, 1.28, 1.08) * mix(0.8, 1.25, broad.g) * mix(0.9, 1.25, marks.g);
		// Wheels have polished two lines and left oil between them; cracks are filled with sand.
		float crack = smoothstep(0.018, 0.0, abs(mid.a - 0.5)) + smoothstep(0.012, 0.0, abs(close.a - 0.47)) * smoothstep(0.5, 0.7, broad.r);
		tar = mix(tar, sand_tone * 0.75, clamp(crack, 0.0, 1.0) * 0.7);
		tar *= 1.0 - 0.3 * smoothstep(0.62, 0.8, marks.r);
		base = mix(base, tar, road); n = mix(n, m, road); hard = road; high = mix(high, c.a, road); shine = road * 0.08;
	}
	if (flag > 0.001) {
		vec4 c = texture(flag_c, uv / 2.4), m = texture(flag_n, uv / 2.4);
		vec3 f = c.rgb * vec3(1.14, 1.04, 0.9) * mix(0.8, 1.15, mid.b) * mix(0.85, 1.1, marks.a);
		base = mix(base, f, flag); n = mix(n, m, flag); hard = max(hard, flag); high = mix(high, c.a, flag); shine = max(shine, flag * 0.06);
	}
	if (sett > 0.001) {
		vec4 c = texture(sett_c, uv / 2.1), m = texture(sett_n, uv / 2.1);
		vec3 f = c.rgb * vec3(1.3, 1.1, 0.86) * mix(0.85, 1.2, broad.r) * mix(0.88, 1.1, marks.a);
		base = mix(base, f, sett); n = mix(n, m, sett); hard = max(hard, sett); high = mix(high, c.a, sett); shine = max(shine, sett * 0.12);
	}
	if (tiled > 0.001) {
		vec4 c = texture(tile_c, uv / 0.8);
		vec3 f = mix(vec3(0.42, 0.37, 0.3), c.rgb * vec3(1.05, 0.95, 0.8), 0.6) * mix(0.55, 1.0, marks.a) * mix(0.8, 1.1, mid.r);
		base = mix(base, f, tiled); n = mix(n, vec4(0.5, 0.5, 0.45, 1.0), tiled); hard = max(hard, tiled); high = mix(high, 0.4, tiled);
	}
	// Sand lies in joints first, then over everything where it has drifted.
	float lies = w.a * 1.15 + (mid.g - 0.5) * 0.7 + (broad.b - 0.45) * 0.5 + (close.r - 0.5) * 0.25;
	float cover = smoothstep(high - 0.12, high + 0.2, lies) * hard;
	cover = max(cover, hard * 0.16 * (1.0 - high));
	vec3 fine = sc.rgb * dust * 2.25 * mix(0.9, 1.12, mid.b);
	base = mix(base, fine, cover * 0.94);
	n = mix(n, mix(vec4(0.5, 0.5, 0.96, 1.0), sn, 0.6), cover);
	shine *= 1.0 - cover;
	// Dirt gathers along walls.
	base *= mix(1.0, 0.74, UV.y * (0.5 + 0.5 * close.g));
	// Sand that is moving: thin veils that snake along with the wind, near the eye only.
	float far = length(VERTEX);
	vec2 along = normalize(wind.xy + vec2(0.0001)), across = vec2(-along.y, along.x);
	vec2 flow = vec2(dot(uv, along), dot(uv, across));
	float veil = texture(blend, vec2(flow.x / 11.0 - wind.w * 0.19, flow.y / 2.6 + sin(flow.x * 0.35 + wind.w * 0.6) * 0.07)).g * texture(blend, vec2(flow.x / 31.0 - wind.w * 0.11, flow.y / 13.0)).r;
	veil = smoothstep(0.27, 0.5, veil) * clamp(wind.z, 0.0, 1.5) * (1.0 - smoothstep(30.0, 70.0, far)) * (1.0 - tiled);
	base = mix(base, dust * 1.12, veil * 0.42);
	vec2 tilt = (n.rg * 2.0 - 1.0);
	NORMAL = normalize((VIEW_MATRIX * vec4(normalize(normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz) + vec3(tilt.x, 0.0, tilt.y) * 1.1 * (1.0 - veil * 0.6)), 0.0)).xyz);
	vec2 air = sky_at(world, vec3(0, 1, 0));
	base *= dye;
	ALBEDO = base * mix(1.0, n.a, 0.6);
	AO = n.a * air.x;
	EMISSION = base * sun_bounce * air.y;
	ROUGHNESS = clamp(n.b - shine, 0.3, 1.0);
	SPECULAR = 0.35;
}
