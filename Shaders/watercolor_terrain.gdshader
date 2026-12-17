shader_type canvas_item;

// L2 Destructible Watercolor Terrain + Washi Tape + Sculpted Bedrock Shader (M4)
// Mask B channel material encoding:
//   B >= 0.75 -> Destructible Watercolor Earth (ochre / olive / wet-edge pigment + 3.5px ink outline)
//   0.30 <= B < 0.75 -> Washi Tape Patch / Bridge / Parapet (warm paper + pen-blue diagonal stripes)
//   B < 0.30 -> Indestructible Sculpted Bedrock (graphite architectural cross-hatch foundation)

uniform vec4 ink_color : source_color = vec4(0.1020, 0.0902, 0.0824, 1.0);        // #1A1715
uniform vec4 ochre_color : source_color = vec4(0.776, 0.631, 0.396, 1.0);         // Warm ochre
uniform vec4 olive_color : source_color = vec4(0.494, 0.565, 0.349, 1.0);         // Olive watercolor
uniform vec4 deep_earth_color : source_color = vec4(0.569, 0.435, 0.294, 1.0);    // Deeper sienna wash
uniform vec4 washi_base_color : source_color = vec4(0.955, 0.925, 0.840, 1.0);    // Warm masking tape
uniform vec4 washi_stripe_color : source_color = vec4(0.114, 0.357, 0.620, 1.0);  // Pen blue stripe (#1D5B9E)
uniform vec4 bedrock_base_color : source_color = vec4(0.685, 0.675, 0.650, 1.0);  // Slate pencil stone
uniform vec4 bedrock_hatch_color : source_color = vec4(0.320, 0.315, 0.305, 1.0); // 2B graphite cross-hatch
uniform float outline_width = 3.5;
uniform float wet_edge_width = 11.0;
uniform float topsoil_depth = 22.0;

float hash21(vec2 p) {
    p = fract(p * vec2(234.34, 435.345));
    p += dot(p, p + 34.23);
    return fract(p.x * p.y);
}

float value_noise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = hash21(i);
    float b = hash21(i + vec2(1.0, 0.0));
    float c = hash21(i + vec2(0.0, 1.0));
    float d = hash21(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

float fbm(vec2 p) {
    float v = 0.0;
    float amp = 0.5;
    for (int i = 0; i < 4; i++) {
        v += amp * value_noise(p);
        p *= 2.03;
        amp *= 0.5;
    }
    return v;
}

float min_alpha_ring(sampler2D tex, vec2 uv, vec2 pixel_size, float radius) {
    float d = radius * 0.70710678;
    float m = 1.0;
    m = min(m, texture(tex, uv + vec2( radius,  0.0) * pixel_size).a);
    m = min(m, texture(tex, uv + vec2(-radius,  0.0) * pixel_size).a);
    m = min(m, texture(tex, uv + vec2( 0.0,  radius) * pixel_size).a);
    m = min(m, texture(tex, uv + vec2( 0.0, -radius) * pixel_size).a);
    m = min(m, texture(tex, uv + vec2( d,  d) * pixel_size).a);
    m = min(m, texture(tex, uv + vec2(-d,  d) * pixel_size).a);
    m = min(m, texture(tex, uv + vec2( d, -d) * pixel_size).a);
    m = min(m, texture(tex, uv + vec2(-d, -d) * pixel_size).a);
    return m;
}

void fragment() {
    vec4 mask_sample = texture(TEXTURE, UV);
    if (mask_sample.a < 0.5) {
        discard;
    }

    vec2 px_pos = UV / TEXTURE_PIXEL_SIZE;

    // Subtle hand-inked nib wobble on outline thickness
    float wobble = (value_noise(px_pos * 0.065) - 0.5) * 0.9;
    float eff_outline = max(1.5, outline_width + wobble);

    // 8-direction boundary sampling for automatic charcoal ink outline
    float ring_outer = min_alpha_ring(TEXTURE, UV, TEXTURE_PIXEL_SIZE, eff_outline);
    float ring_mid = min_alpha_ring(TEXTURE, UV, TEXTURE_PIXEL_SIZE, eff_outline * 0.55);
    float outline_mask = 1.0 - min(ring_outer, ring_mid);

    float grain = value_noise(px_pos * 0.22);
    vec3 final_col;

    if (mask_sample.b < 0.30) {
        // Indestructible Sculpted Bedrock: architectural graphite cross-hatch with crisp top seam
        float hatch_a = smoothstep(0.76, 0.92, sin((px_pos.x + px_pos.y) * 0.42));
        float hatch_b = smoothstep(0.84, 0.96, sin((px_pos.x - px_pos.y) * 0.36));
        float stone_wash = fbm(px_pos * 0.012);
        vec3 rock = bedrock_base_color.rgb * (0.90 + 0.16 * stone_wash);
        rock = mix(rock, bedrock_hatch_color.rgb, clamp(hatch_a * 0.42 + hatch_b * 0.26, 0.0, 0.65));
        rock += (grain - 0.5) * 0.05;

        // Subtle dark ink seam where soil meets bedrock top edge
        float above_b = texture(TEXTURE, UV + vec2(0.0, -3.5) * TEXTURE_PIXEL_SIZE).b;
        float seam = step(0.30, above_b);
        final_col = mix(rock, ink_color.rgb, max(smoothstep(0.2, 0.75, outline_mask), seam * 0.75));
        COLOR = vec4(final_col, 1.0);
    } else if (mask_sample.b < 0.75) {
        // Washi Tape patched terrain / bridge / parapet: warm masking paper with pen-blue diagonal stripes
        float stripe_wave = sin((px_pos.x + px_pos.y) * 0.32);
        float stripe_mask = smoothstep(0.35, 0.58, stripe_wave);
        vec3 tape_col = mix(washi_base_color.rgb, washi_stripe_color.rgb, stripe_mask * 0.32);
        tape_col += (grain - 0.5) * 0.045;
        final_col = mix(tape_col, ink_color.rgb, smoothstep(0.2, 0.75, outline_mask));
        COLOR = vec4(final_col, 0.95);
    } else {
        // Inner watercolor wet-edge pigment ring
        float wet_far = min_alpha_ring(TEXTURE, UV, TEXTURE_PIXEL_SIZE, wet_edge_width);
        float wet_near = min_alpha_ring(TEXTURE, UV, TEXTURE_PIXEL_SIZE, wet_edge_width * 0.55);
        float wet_mask = clamp((1.0 - wet_far) * 0.55 + (1.0 - wet_near) * 0.45, 0.0, 1.0);

        // Procedural watercolor washes (ochre / olive / deep earth)
        float wash_a = fbm(px_pos * 0.0055);
        float wash_b = fbm(px_pos * 0.013 + vec2(17.3, 9.1));

        // Slight olive tint near upper exposed terrain surface
        float above_a = texture(TEXTURE, UV + vec2(0.0, -topsoil_depth) * TEXTURE_PIXEL_SIZE).a;
        float topsoil_factor = clamp((1.0 - above_a) * (0.65 + 0.35 * wash_b), 0.0, 1.0);

        vec3 base_col = mix(ochre_color.rgb, deep_earth_color.rgb, smoothstep(0.32, 0.72, wash_a));
        base_col = mix(base_col, olive_color.rgb, clamp(wash_b * 0.55 + topsoil_factor * 0.65, 0.0, 0.85));

        base_col += (grain - 0.5) * 0.065;
        base_col *= (0.94 + 0.12 * wash_b);

        vec3 wet_edge_col = base_col * vec3(0.74, 0.71, 0.66);
        final_col = mix(base_col, wet_edge_col, wet_mask * 0.72);
        final_col = mix(final_col, ink_color.rgb, smoothstep(0.2, 0.75, outline_mask));
        COLOR = vec4(final_col, 1.0);
    }
}
