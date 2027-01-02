shader_type spatial;
render_mode unshaded, depth_test_disabled, cull_disabled, shadows_disabled, fog_disabled;
// The glass of a scope: clear, with the reticle and the dark edge that slides in when the eye is off centre.
// It is laid over what is already drawn and never reads the picture back: that copy is made before smoke is drawn, and a scope would see through it.
uniform float radius = 0.023;
uniform float aim = 1.0;
uniform vec2 slip = vec2(0.0);      // extra shift of the eye, in lens widths
uniform vec3 mark : source_color = vec3(1.0, 0.16, 0.08);
varying vec3 from;
varying vec3 at;

void vertex() {
	at = VERTEX;
	from = (inverse(MODEL_MATRIX) * vec4(CAMERA_POSITION_WORLD, 1.0)).xyz;
}

float line(float off, float half_wide, float pixel) { return clamp((half_wide - abs(off)) / pixel + 0.5, 0.0, 1.0); }

void fragment() {
	float r = length(at.xy) / radius, soft = fwidth(r);
	// Where this ray points from the sight line. The reticle sits as far away as the target, so it marks it from anywhere behind the glass.
	vec3 ray = at - from;
	vec2 mil = ray.xy / max(-ray.z, 1e-4) * 1000.0;
	float pixel = max(fwidth(mil.x), 1e-4);
	float ink = 0.0;
	// Fine cross with a gap at the middle, steps every two thousandths, and heavy posts toward the edge.
	float thin = max(0.045, pixel * 0.55);
	vec2 a = abs(mil);
	float below = step(mil.y, 0.0);
	ink = max(ink, line(mil.y, thin, pixel) * step(0.9, a.x));
	ink = max(ink, line(mil.x, thin, pixel) * step(0.9, a.y) * below);
	for (int i = 1; i <= 5; i++) {
		float step_at = float(i) * 2.0, wide = i == 5 ? 0.75 : 0.45;
		ink = max(ink, line(a.x - step_at, thin, pixel) * step(a.y, wide));
		ink = max(ink, line(mil.y + step_at, thin, pixel) * step(a.x, wide));
	}
	float heavy = max(0.34, pixel);
	ink = max(ink, line(mil.y, heavy, pixel) * smoothstep(12.0, 12.0 + pixel, a.x));
	ink = max(ink, line(mil.x, heavy, pixel) * smoothstep(12.0, 12.0 + pixel, a.y) * below);
	float spot = length(mil);
	float lit = clamp((max(0.34, pixel * 1.3) - spot) / pixel + 0.5, 0.0, 1.0), halo = exp(-spot * spot * 1.6) * 0.35;
	// The eye's own circle of light. Off centre it slides over the glass the other way.
	vec2 off = -from.xy / radius * 2.6 + slip;
	float shade = smoothstep(0.80, 1.03, length(at.xy / radius - off) + 0.0);
	float rim = smoothstep(0.86, 1.0, r);
	shade = max(shade, rim * 0.9);
	shade = mix(1.0, shade, smoothstep(0.5, 1.0, aim));

	// Each of these is laid over the last, and what none of them covers is left as it is.
	vec3 color = vec3(0.004);
	float cover = ink * 0.94;
	float glow = clamp(lit + halo * 0.6, 0.0, 1.0);
	color = mix(color, mark * 2.2, glow / max(glow + cover * (1.0 - glow), 1e-4));
	cover = glow + cover * (1.0 - glow);
	color = mix(color, vec3(0.003, 0.003, 0.004), shade / max(shade + cover * (1.0 - shade), 1e-4));
	cover = shade + cover * (1.0 - shade);
	// A faint blue catch of light on the coating.
	color += vec3(0.006, 0.01, 0.018) * smoothstep(0.72, 0.97, r) * smoothstep(0.1, 0.9, dot(normalize(at.xy + vec2(1e-5)), vec2(-0.6, 0.8)));
	ALBEDO = color;
	ALPHA = cover * (1.0 - smoothstep(1.0 - soft, 1.0 + soft, r));
}
