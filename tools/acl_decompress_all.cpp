// acl_decompress_all.cpp — ACL 2.1.0 全量解压 → values.f32 / times.f32
// 关键点：
//   1) 游戏缓冲是 [size][hash][magic]... → 传给 ACL 要 +4（指向 hash）
//   2) ACL 2.x 用 writer 模式
#include <acl/decompression/decompress.h>
#include <acl/core/compressed_tracks.h>
#include <acl/core/error_result.h>
#include <rtm/qvvf.h>
#include <rtm/vector4f.h>
#include <rtm/quatf.h>

#include <cstdio>
#include <cstring>
#include <vector>
#include <string>

struct qvv_writer final : public acl::track_writer
{
    rtm::qvvf* out;
    explicit qvv_writer(rtm::qvvf* o)
        : acl::track_writer(), out(o) {}

    void RTM_SIMD_CALL write_rotation(uint32_t i, rtm::quatf_arg0 v)      { out[i].rotation = v; }
    void RTM_SIMD_CALL write_translation(uint32_t i, rtm::vector4f_arg0 v){ out[i].translation = v; }
    void RTM_SIMD_CALL write_scale(uint32_t i, rtm::vector4f_arg0 v)      { out[i].scale = v; }
};

static void put10(FILE* f, const rtm::qvvf& q)
{
    float o[10];
    const rtm::vector4f r = rtm::quat_to_vector(q.rotation);
    o[0]=rtm::vector_get_x(r); o[1]=rtm::vector_get_y(r);
    o[2]=rtm::vector_get_z(r); o[3]=rtm::vector_get_w(r);
    o[4]=rtm::vector_get_x(q.translation);
    o[5]=rtm::vector_get_y(q.translation);
    o[6]=rtm::vector_get_z(q.translation);
    o[7]=rtm::vector_get_x(q.scale);
    o[8]=rtm::vector_get_y(q.scale);
    o[9]=rtm::vector_get_z(q.scale);
    fwrite(o, sizeof(float), 10, f);
}

int main(int argc, char** argv)
{
    if (argc < 2) { printf("usage: acl_decompress_all <clip.transform.bin> [outdir]\n"); return 1; }
    const char* in = argv[1];
    std::string dir = (argc > 2) ? argv[2] : ".";

    FILE* f = fopen(in, "rb");
    if (!f) { printf("open failed: %s\n", in); return 1; }
    fseek(f, 0, SEEK_END); long sz = ftell(f); fseek(f, 0, SEEK_SET);
    std::vector<unsigned char> raw((size_t)sz);
    fread(raw.data(), 1, (size_t)sz, f); fclose(f);
    printf("input : %s (%ld B)\n", in, sz);
    if (sz < 32) { printf("too small\n"); return 1; }

    // --- 偏移 4 字节 ---
    acl::error_result err;
    const acl::compressed_tracks* tracks = acl::make_compressed_tracks(raw.data() + 4, &err);
    if (!tracks) {
        printf("+4 FAILED: %s\n", err.c_str());
        err.reset();
        tracks = acl::make_compressed_tracks(raw.data(), &err);
        if (!tracks) { printf("+0 FAILED: %s\n", err.c_str()); return 2; }
        printf("offset +0 OK\n");
    } else printf("offset +4 OK\n");

    const uint32_t ntr = tracks->get_num_tracks();
    const uint32_t ns  = tracks->get_num_samples_per_track();
    const float    rate = tracks->get_sample_rate();
    printf("version=%u tracks=%u samples=%u rate=%.3f dur=%.3f\n",
           (unsigned)tracks->get_version(), ntr, ns, rate, tracks->get_duration());

    acl::decompression_context<acl::default_transform_decompression_settings> ctx;
    if (!ctx.initialize(*tracks)) {
        printf("initialize FAILED\n"); return 3;
    }

    char vp[512], tp[512], cp[512];
    snprintf(vp, sizeof(vp), "%s/values.f32", dir.c_str());
    snprintf(tp, sizeof(tp), "%s/times.f32", dir.c_str());
    snprintf(cp, sizeof(cp), "%s/frame0.csv", dir.c_str());
    FILE* fv = fopen(vp, "wb"); FILE* ft = fopen(tp, "wb"); FILE* fc = fopen(cp, "w");
    if (!fv || !ft) { printf("cannot write\n"); return 1; }
    if (fc) fprintf(fc, "track,qx,qy,qz,qw,px,py,pz,sx,sy,sz\n");

    std::vector<rtm::qvvf> samples(ntr);
    qvv_writer writer(samples.data());
    long bad_q = 0;

    for (uint32_t s = 0; s < ns; ++s) {
        const float t = (float)s / rate;
        ctx.seek(t, acl::sample_rounding_policy::none);
        ctx.decompress_tracks(writer);
        fwrite(&t, sizeof(float), 1, ft);
        for (uint32_t i = 0; i < ntr; ++i) {
            if (s == 0) {
                const rtm::vector4f r = rtm::quat_to_vector(samples[i].rotation);
                float qx=rtm::vector_get_x(r), qy=rtm::vector_get_y(r),
                      qz=rtm::vector_get_z(r), qw=rtm::vector_get_w(r);
                float n = sqrtf(qx*qx+qy*qy+qz*qz+qw*qw);
                if (fabsf(n-1.0f) > 0.02f) bad_q++;
                if (fc) fprintf(fc, "%u,%.6f,%.6f,%.6f,%.6f,%.6f,%.6f,%.6f,%.6f,%.6f,%.6f\n",
                    i, qx,qy,qz,qw,
                    rtm::vector_get_x(samples[i].translation),
                    rtm::vector_get_y(samples[i].translation),
                    rtm::vector_get_z(samples[i].translation),
                    rtm::vector_get_x(samples[i].scale),
                    rtm::vector_get_y(samples[i].scale),
                    rtm::vector_get_z(samples[i].scale));
            }
            put10(fv, samples[i]);
        }
    }
    fclose(fv); fclose(ft); if (fc) fclose(fc);

    printf("\nOK\n  %s (%.1f MB)\n  %s\n  %s\n  第0帧四元数模长异常数: %ld / %u\n",
           vp, (double)ns*ntr*10*4/1048576.0, tp, cp, bad_q, ntr);
    return 0;
}
