// COPYRIGHT 2026 Open Rails Android Port contributors.
// Licensed under GPL-3.0-or-later.
//
// Thin C ABI wrapper around ARM astc-encoder (libastcenc) for Android ARM64 NEON.
// Exposes a single stateless RGBA8 -> ASTC 4x4 / 6x6 block encoder call.

#include <cstdint>
#include <cstddef>
#include "astcenc.h"

#define OR_ASTC_EXPORT __attribute__((visibility("default")))

extern "C" {

OR_ASTC_EXPORT int or_astc_version(void) {
    return 1;
}

OR_ASTC_EXPORT int or_astc_encode_rgba(
    const uint8_t* rgba,
    int width,
    int height,
    int block_x,
    int block_y,
    uint8_t* dst,
    size_t dst_len)
{
    if (!rgba || !dst || width <= 0 || height <= 0)
        return -1;
    if ((block_x != 4 && block_x != 6) || block_y != block_x)
        return -2;

    size_t blocks_x = (size_t)((width + block_x - 1) / block_x);
    size_t blocks_y = (size_t)((height + block_y - 1) / block_y);
    size_t required = blocks_x * blocks_y * 16u;
    if (dst_len < required)
        return -3;

    astcenc_config config;
    astcenc_error status = astcenc_config_init(
        ASTCENC_PRF_LDR,
        (unsigned int)block_x,
        (unsigned int)block_y,
        1,
        ASTCENC_PRE_FAST,
        0,
        &config);
    if (status != ASTCENC_SUCCESS)
        return -10;

    astcenc_context* context = nullptr;
    status = astcenc_context_alloc(&config, 1, &context);
    if (status != ASTCENC_SUCCESS || !context)
        return -11;

    astcenc_image image;
    image.dim_x = (unsigned int)width;
    image.dim_y = (unsigned int)height;
    image.dim_z = 1;
    image.data_type = ASTCENC_TYPE_U8;
    void* slices[1] = { const_cast<uint8_t*>(rgba) };
    image.data = slices;

    const astcenc_swizzle swizzle = {
        ASTCENC_SWZ_R,
        ASTCENC_SWZ_G,
        ASTCENC_SWZ_B,
        ASTCENC_SWZ_A
    };

    status = astcenc_compress_image(context, &image, &swizzle, dst, dst_len, 0);
    astcenc_context_free(context);

    return (status == ASTCENC_SUCCESS) ? 0 : -12;
}

} // extern "C"
