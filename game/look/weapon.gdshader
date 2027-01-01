shader_type spatial;
// Weapons: metal and polymer (vertex alpha says which), rubbed bright along the edges and dusty on top.
uniform sampler2D blend : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D grain : filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec3 dust : source_color = vec3(0.6, 0.5, 0.36);
varying vec3 place;
varying vec3 facing;
varying mat3 spin;
//SCOPED uniform vec4 lens = vec4(0.0);   // through a scope: where its glass is, and how wide
//SCOPED varying vec3 from;

void vertex() {
	place = VERTEX;
	facing = NORMAL;
	spin = mat3(MODEL_MATRIX);
//SCOPED 	from = (inverse(MODEL_MATRIX) * vec4(CAMERA_POSITION_WORLD, 1.0)).xyz;
}

void fragment() {
	// The glass shows what is beyond the weapon, not the weapon itself.
//SCOPED 	if (lens.w > 0.0 && place.z < lens.z) { vec2 hit = mix(from.xy, place.xy, (from.z - lens.z) / max(from.z - place.z, 1e-4)); if (length(hit - lens.xy) < lens.w) discard; }
	vec3 n = normalize(facing), a = abs(n), t = vec3(1, 0, 0), b = vec3(0, -1, 0);
	vec2 uv = vec2(place.x, -place.y);
	if (a.y > a.x && a.y > a.z) { uv = place.xz; b = vec3(0, 0, 1); }
	else if (a.x > a.z) { uv = vec2(place.z, -place.y); t = vec3(0, 0, 1); }
	vec4 wide = texture(blend, uv / 0.37 + 0.21), close = texture(blend, uv / vec2(0.11, 0.07)), fine = texture(grain, uv / 0.09);
	float steel = COLOR.a, pixel = length(fwidth(VERTEX)), near = 1.0 - smoothstep(0.0012, 0.004, pixel);
	// How sharply the surface bends here. Edges are where hands, slings and walls rub the finish off.
	float bend = length(fwidth(n)) / max(pixel, 1e-6);
	float rub = smoothstep(130.0, 420.0, bend) * smoothstep(0.38, 0.62, close.r * 0.55 + wide.g * 0.45) * near;
	float scratch = smoothstep(0.66, 0.72, close.a) * smoothstep(0.5, 0.7, wide.b) * 0.35 * near;
	vec3 base = COLOR.rgb * mix(0.78, 1.2, wide.r) * mix(0.92, 1.06, close.g);
	vec3 bare = mix(COLOR.rgb * 1.9 + 0.015, vec3(0.34, 0.33, 0.31), steel);
	base = mix(base, bare, clamp(rub * 0.75 + scratch * steel, 0.0, 1.0));
	// Dust lies on what faces up and gathers in the patches nobody touches.
	float laid = smoothstep(0.2, 0.9, n.y) * 0.1 + smoothstep(0.55, 0.85, wide.a) * 0.1;
	laid *= 1.0 - rub;
	base = mix(base, dust * 0.55, laid);
	float rough = mix(0.68, 0.5, steel) + (close.b - 0.5) * 0.22 + laid * 0.8;
	ALBEDO = base;
	ROUGHNESS = clamp(mix(rough, 0.3, rub * 0.8), 0.18, 1.0);
	METALLIC = steel * mix(0.2, 0.75, rub) * (1.0 - laid);
	SPECULAR = 0.45;
	vec2 tilt = (fine.rg * 2.0 - 1.0) * mix(0.5, 0.16, steel) * near;
	vec3 world = normalize(n + t * tilt.x + b * tilt.y);
	NORMAL = normalize((VIEW_MATRIX * vec4(spin * world, 0.0)).xyz);
}
