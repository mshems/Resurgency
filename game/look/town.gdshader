shader_type spatial;
render_mode cull_disabled;
// Walls and wares of the district. Up to three layers lie over one another and come off with wear: paint, what it was put on, and brick.
// Laid on by position. Vertex color is the tint and its alpha is wear; UV.x is 1 to turn the texture, plus 2 to take the color given to each copy; UV.y shifts it.
#include "res://look/air.gdshaderinc"
uniform sampler2D main_c : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D main_n : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D mid_c : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D mid_n : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D deep_c : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D deep_n : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D blend : filter_linear_mipmap, repeat_enable;
uniform sampler2D grime : filter_linear_mipmap, repeat_enable;
uniform vec3 tiles = vec3(2.0);
uniform int layers = 1;
uniform bool wall = false;          // stands in the weather: pocks, streaks, damp and dust at its foot
uniform bool dyed = false;          // color comes from the tint, the texture only varies it
uniform float relief = 1.0;
uniform float shine = 0.0;
uniform float metal = 0.0;
uniform float dusty = 0.6;
uniform vec3 dust : source_color = vec3(0.6, 0.5, 0.36);
uniform vec3 mid_tint : source_color = vec3(1.0);
varying vec3 place;
varying vec3 facing;
varying vec3 world;
varying vec3 world_way;
varying mat3 spin;
varying vec3 tint;
varying float shifted;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_way = normalize(mat3(MODEL_MATRIX) * NORMAL);
	bool copy = UV.x > 1.5;
	tint = copy ? INSTANCE_CUSTOM.rgb * COLOR.rgb : COLOR.rgb;
	spin = wall ? mat3(1.0) : mat3(normalize(MODEL_MATRIX[0].xyz), normalize(MODEL_MATRIX[1].xyz), normalize(MODEL_MATRIX[2].xyz));
	place = wall ? world : VERTEX;
	facing = wall ? world_way : NORMAL;
	shifted = UV.y + (wall ? 0.0 : fract(dot(MODEL_MATRIX[3].xyz, vec3(0.37, 0.71, 0.53))));
}

float ground_under(vec3 p) { return p.z < -62.7 && p.y > 3.55 ? 3.6 : (p.y < -0.03 ? -2.6 : (p.z < -56.1 && p.y > 3.55 ? 3.6 : 0.0)); }

void fragment() {
	vec3 n = normalize(facing), a = abs(n), t, b;
	vec2 uv;
	if (a.y > a.x && a.y > a.z) { uv = place.xz; t = vec3(1, 0, 0); b = vec3(0, 0, 1); }
	else if (a.x > a.z) { uv = vec2(place.z, -place.y); t = vec3(0, 0, 1); b = vec3(0, -1, 0); }
	else { uv = vec2(place.x, -place.y); t = vec3(1, 0, 0); b = vec3(0, -1, 0); }
	vec2 flat_uv = uv;
	bool turned = mod(UV.x + 0.5, 2.0) >= 1.0 && UV.x > 0.5 && (UV.x < 1.5 || UV.x > 2.5);
	if (turned) { uv = uv.yx; vec3 s = t; t = b; b = s; }
	uv += shifted * vec2(3.7, 7.3);
	vec4 c = texture(main_c, uv / tiles.x), m = texture(main_n, uv / tiles.x);
	vec3 average = textureLod(main_c, vec2(0.5), 10.0).rgb;
	vec3 base = dyed ? tint * c.rgb / average : c.rgb * tint;
	vec4 broad = texture(blend, flat_uv / (wall ? 9.3 : 3.1) + 0.13 + (wall ? 0.0 : shifted)), close = texture(blend, flat_uv / 2.1 + 0.37);
	vec4 marks = texture(grime, flat_uv / 5.3 + broad.rg * 0.05);
	float rough = m.b, shade = m.a;
	vec2 tilt = (m.rg * 2.0 - 1.0) * relief;
	float side = 1.0 - smoothstep(0.35, 0.75, n.y);
	float up = wall ? world.y - ground_under(world) : 3.0;
	float wear = COLOR.a;
	if (wall) base *= mix(0.84, 1.12, broad.b) * mix(0.93, 1.06, marks.a);
	float bare = 0.0;
	if (layers > 1) {
		// Where paint has come off: old patches, more of them low down, with ragged edges that follow the surface.
		float foot = side * (1.0 - smoothstep(0.0, 1.5, up)) * 0.16;
		float at = broad.r * 0.48 + marks.g * 0.27 + close.g * 0.2 + (c.a - 0.5) * 0.12 + foot + wear * 0.42;
		float e1 = 0.84, e2 = 0.985;
		float w = max(fwidth(at), 0.006);
		bare = smoothstep(e1, e1 + w * 1.5, at);
		vec4 mc = texture(mid_c, flat_uv / tiles.y), mn = texture(mid_n, flat_uv / tiles.y);
		vec3 under = mc.rgb * mid_tint * mix(vec3(1.0), tint * 1.25, 0.35);
		// Faded paint at the rim of a patch, then a dark lip under it.
		base = mix(base, mix(base, vec3(dot(base, vec3(0.33))) * 1.25, 0.5), smoothstep(e1 - 0.05, e1, at) * (1.0 - bare));
		under *= 1.0 - 0.42 * (1.0 - smoothstep(e1 + 0.004, e1 + 0.022, at));
		base = mix(base, under, bare);
		rough = mix(rough, mn.b, bare); shade = mix(shade, mn.a, bare); tilt = mix(tilt, (mn.rg * 2.0 - 1.0) * relief, bare);
		if (layers > 2) {
			float open = smoothstep(e2, e2 + w * 1.5, at);
			vec4 dc = texture(deep_c, flat_uv / tiles.z), dn = texture(deep_n, flat_uv / tiles.z);
			vec3 brick = dc.rgb * (1.0 - 0.6 * (1.0 - smoothstep(e2 + 0.006, e2 + 0.035, at)));
			base = mix(base, brick, open);
			rough = mix(rough, dn.b, open); shade = mix(shade, dn.a, open); tilt = mix(tilt, (dn.rg * 2.0 - 1.0) * relief * 1.3, open);
		}
	}
	if (wall) {
		float streaks = side * smoothstep(0.35, 0.95, texture(grime, flat_uv * vec2(0.16, 0.07) + 0.31).r) * 0.34;
		base *= 1.0 - streaks;
		// Rounds have struck here and there.
		vec2 pock_uv = flat_uv / 2.7;
		float where = smoothstep(0.58, 0.72, texture(blend, flat_uv / 17.0 + 0.71).g) * side;
		float pock = texture(grime, pock_uv).b - 0.5;
		base = mix(base, mix(vec3(0.62, 0.58, 0.5), base, 0.35), where * smoothstep(0.03, 0.2, pock));
		base *= 1.0 - where * smoothstep(0.02, 0.3, -pock) * 0.62;
		// Damp, then splashed dust, along the foot of the wall.
		float damp = side * (1.0 - smoothstep(0.1, 0.55 + 0.9 * close.r, up)) * smoothstep(-0.1, 0.05, up);
		base = mix(base, base * vec3(0.66, 0.6, 0.54), damp * 0.6);
		float low = side * (1.0 - smoothstep(0.0, 0.3 + 0.75 * close.g, up));
		base = mix(base, dust * (0.62 + 0.5 * close.g), low * dusty);
	}
	// What the wind has laid on ledges and sills.
	float level = smoothstep(0.45, 0.85, normalize(spin * n).y);
	float lies = level * dusty * mix(0.35, 1.0, smoothstep(0.25, 0.7, close.r + (0.5 - c.a) * 0.5));
	base = mix(base, dust * (0.75 + 0.35 * close.b), lies * 0.8);
	rough = mix(rough, 0.95, lies);
	vec3 way = normalize(n + t * tilt.x + b * tilt.y);
	if (!FRONT_FACING) way = -way;
	vec3 out_way = normalize(spin * way);
	NORMAL = normalize((VIEW_MATRIX * vec4(out_way, 0.0)).xyz);
	vec2 air = sky_at(world, FRONT_FACING ? world_way : -world_way);
	ALBEDO = base * mix(1.0, shade, 0.6);
	AO = shade * air.x;
	EMISSION = base * shade * sun_bounce * air.y;
	ROUGHNESS = clamp(rough - shine * (1.0 - lies), 0.08, 1.0);
	METALLIC = metal * (1.0 - lies) * (1.0 - bare);
	SPECULAR = 0.35;
}
