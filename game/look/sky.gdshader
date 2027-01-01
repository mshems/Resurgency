shader_type sky;
// A dusty sky: haze that glows round the sun, heaped cloud lit from the sun's side with thin streaks above it, a band of colour along the horizon, and bare hills far off.
uniform sampler2D blend : filter_linear_mipmap, repeat_enable;
uniform vec3 top : source_color;
uniform vec3 horizon : source_color;
uniform vec3 low : source_color;        // what lies below the horizon
uniform vec3 sun : source_color;
uniform float glow = 1.0;
uniform float cloud = 0.5;
uniform vec3 hill : source_color;
uniform vec3 ember : source_color = vec3(1.0, 0.6, 0.3);   // what the horizon under the sun turns to
uniform float ember_power = 0.0;
uniform vec3 cloud_lit : source_color = vec3(1.0);
uniform vec3 cloud_dark : source_color = vec3(0.6);
uniform float disc = 1.0;

float range(float around, float scale, float seed) {
	return texture(blend, vec2(around * scale, seed)).r * 0.6 + texture(blend, vec2(around * scale * 3.0, seed + 0.31)).g * 0.28 + texture(blend, vec2(around * scale * 11.0, seed + 0.7)).b * 0.07;
}

float heap(vec2 p) {
	return texture(blend, p).r * 0.58 + texture(blend, p * 2.9 + 0.31).r * 0.27 + texture(blend, p * 8.3 + 0.7).g * 0.15;
}

void sky() {
	vec3 d = EYEDIR;
	float up = max(d.y, 0.0);
	vec3 to_sun = LIGHT0_ENABLED ? LIGHT0_DIRECTION : vec3(0.0, 1.0, 0.0);
	float near = LIGHT0_ENABLED ? max(dot(d, to_sun), 0.0) : 0.0;
	float toward = dot(normalize(d.xz + vec2(1e-5)), normalize(to_sun.xz + vec2(1e-5))) * 0.5 + 0.5;
	vec3 c = mix(horizon, top, 1.0 - exp(-up * 3.8));
	// Low sun: the horizon burns under it and stays cool across from it.
	float band = exp(-up * 6.5) * ember_power;
	c = mix(c, ember, band * (0.12 + 0.88 * toward * toward));
	c = mix(c, mix(c, ember, 0.55), ember_power * exp(-up * 2.2) * pow(toward, 3.0) * 0.6);
	// Haze lights up toward the sun, most of all low down.
	float haze = exp(-up * 5.5);
	c += sun * glow * (0.34 * pow(near, 5.0) * (0.35 + 0.65 * haze) + 0.55 * pow(near, 60.0) + 1.1 * pow(near, 700.0));
	c += sun * disc * 24.0 * smoothstep(0.99988, 0.99994, near);
	if (d.y > 0.012) {
		vec2 at = d.xz / (d.y + 0.1);
		float fade = smoothstep(0.012, 0.16, d.y);
		// Streaks, very high.
		float thin = texture(blend, at * vec2(0.03, 0.075) + 0.2).r * 0.55 + texture(blend, at * vec2(0.1, 0.24) + 0.6).g * 0.3 + texture(blend, at * vec2(0.33, 0.7)).b * 0.15;
		float veil = smoothstep(0.52, 0.9, thin) * fade;
		c = mix(c, mix(horizon * 1.15, cloud_lit, 0.45) + sun * glow * 0.5 * pow(near, 8.0), veil * cloud * 0.55);
		// Heaps below them. A second look a little nearer the sun says which side of a heap this is.
		vec2 p = at * 0.043 + vec2(0.17, 0.42);
		vec2 sun_at = to_sun.xz / (max(to_sun.y, 0.0) + 0.1);
		vec2 lean = normalize(sun_at - at + vec2(1e-4)) * 0.011;
		float here = heap(p), there = heap(p + lean);
		float edge = 0.78 - cloud * 0.42;
		float thick = smoothstep(edge, edge + 0.2, here);
		float body = smoothstep(edge, edge + 0.42, here);
		float lit = clamp(0.55 + (here - there) * 9.0, 0.0, 1.0) * (1.0 - 0.55 * body);
		vec3 heap_c = mix(cloud_dark, cloud_lit, lit);
		// A bright rim where the sun is behind thin cloud.
		heap_c += sun * glow * (1.0 - body) * (0.9 * pow(near, 10.0) + 0.25 * pow(near, 3.0));
		// Far heaps sink into the haze.
		heap_c = mix(c, heap_c, 0.35 + 0.65 * smoothstep(0.03, 0.3, d.y));
		c = mix(c, heap_c, thick * fade);
	}
	float around = atan(d.x, d.z) / 6.28318 + 0.5;
	float far_hill = 0.012 + 0.075 * range(around, 2.0, 0.13), close_hill = -0.004 + 0.055 * range(around, 3.0, 0.57);
	vec3 lit = sun * glow * 0.2 * pow(near, 6.0);
	vec3 far_tone = mix(mix(horizon, ember, band * toward * toward), hill, 0.2);
	float w = fwidth(d.y) + 0.0015;
	c = mix(c, far_tone + lit, smoothstep(far_hill + w, far_hill - w, d.y));
	c = mix(c, mix(far_tone, hill, 0.3) + lit, smoothstep(close_hill + w, close_hill - w, d.y));
	c = mix(c, low, smoothstep(0.0, -0.12, d.y));
	COLOR = c;
}
