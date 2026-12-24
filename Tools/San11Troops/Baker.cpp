#define NOMINMAX
#include <windows.h>
#include "externs.h"
#include <algorithm>
#include <bit>
#include <cstdio>
#include <cstdlib>
#include <vector>
#include <cmath>
#include <cstring>
using namespace san11::rebuild;
using word = unsigned int;
using Ptr = word*;
static int a(const void* p) {return reinterpret_cast<int>(p);}
static Ptr ptr(word p) {return reinterpret_cast<Ptr>(p);}
// Offline bridge for the 32-bit Batch 977 rebuild. No launcher, scenario or D3D
// device is used. The KSEF systems produce the same draw records that 442AD0
// consumes. Unity performs billboard orientation and the final projection.
struct Sample {
    unsigned char type, blend;
    unsigned short tick;
    int image;
    word tint;
    float width, height, angle, uv[4], position[3], right[3], up[3];
};
static_assert(sizeof(Sample)==76);

static void collect(Ptr def, int tick, float z, std::vector<Sample>& output) {
    if ((def[1]&65535)==3) {
        // 45C6F0: use the unique template list, not the references in each
        // emitter. Two emitters are allowed to share one live particle list.
        for (word i=0;i<def[76];i++) collect(ptr(ptr(def[80])[i]),tick,z,output);
        return;
    }
    // 45D440/45D5C0/45D900: go through all live blocks before view culling.
    for (auto b=ptr(def[7]);b;b=ptr(b[5]))
        for (auto node=ptr(b[7]);node;node=ptr(node[3])) {
            auto rec=node+4;
            if (rec[0]>3 || (rec[1]&65535)>1) std::exit(12);
            Sample s{};
            s.type=static_cast<unsigned char>(rec[0]);
            s.blend=static_cast<unsigned char>(rec[1]);
            s.tick=static_cast<unsigned short>(tick);
            s.image=rec[2]&65535;
            s.tint=rec[4];
            std::memcpy(&s.width,rec+5,7*sizeof(float));
            const auto transform=rec+12;
            if (s.type>=2) {
                std::memcpy(s.right,transform,12);
                std::memcpy(s.up,transform+4,12);
                std::memcpy(s.position,transform+12,12);
            } else std::memcpy(s.position,transform,12);
            s.position[2]-=z;
            if (s.tint>>24 && s.width!=0 && s.height!=0) output.push_back(s);
        }
}
int main(int argc,char** argv) {
    if (argc!=4) return 1;
    char* end=nullptr;
    const long id=strtol(argv[2],&end,10);
    if (end==argv[2] || *end) return 1;
    // Duel weapon ribbons (197) depend on live joints and are sampled in Unity.
    // 51AA70 and 51AF60: descent, impact, and platform collapse.
    const bool debate=id==220 || id==226 || id==232 || id==238 || id==240 || id==241;
    const bool duel=(id>=185 && id<=217 && id!=197) || debate;
    const bool season=(id>=0 && id<=3) || id==26;
    if (!season && !duel && (id<36 || id>88)) return 1;
    auto file=fopen(argv[1],"rb");
    if (!file) return 1;
    word entry[2]{};
    if (fseek(file,16+8*(125+id),SEEK_SET) || fread(entry,8,1,file)!=1 ||
        entry[1]<188 || entry[1]>0x100000 || fseek(file,entry[0],SEEK_SET)) return 1;
    std::vector<char> data(entry[1]);
    if (fread(data.data(),data.size(),1,file)!=1 || std::memcmp(data.data(),"KSEF0131",8)) return 1;
    fclose(file);
    word sourceTag=2166136261u;
    if (duel || season)
        for (unsigned char byte:data) sourceTag=(sourceTag^byte)*16777619u;
    PlatformRelocateFunctionPointers();
    InitStaticObjects();
    InitRenderObjects();
    // Reject stale .libs containing the old longitude divisor at 468F65.
    alignas(16) float shell[32]{}, sample[4]{};
    shell[4]=shell[9]=shell[14]=shell[19]=1;
    shell[20]=40; shell[21]=60; shell[22]=-3.14159f; shell[23]=3.14159f;
    shell[27]=-1; shell[28]=1;
    sub_444040(11977);
    for(int i=0;i<128;i++) {
        reinterpret_cast<decltype(&sub_468F00)>(off_795980[2])(shell,reinterpret_cast<int**>(sample),0,0);
        float radius=std::hypot(sample[0],sample[1],sample[2]);
        if (!(radius>=39.9f && radius<=60.1f)) return 11;
    }
    sub_444040(11977);
    alignas(16) word pool[16]{}, m[256]{};
    if(!sub_4439A0(pool,a(_aligned_malloc(64<<20,16)),4<<20))return 2;
    sub_45A820(m);
    if(!sub_45A620(m,a(pool),4096,244))return 3;
    m[197]=1;m[207]=9;
    int slot{},n{};
    if(!sub_45A320(m,a(data.data()),&slot,&n,0))return 4;
    auto packet=ptr(sub_45A270(m,slot));
    sub_457900(packet);
    sub_457BD0(packet,1,a(m+183));
    alignas(16) float cam[128]{},eye[]{0,64,76,1},aim[]{0,0,0,1};
    if (season) {
        eye[1]=eye[2]=0;
        aim[2]=-100;
    }
    sub_441F60(a(cam),a(eye),a(aim),std::bit_cast<int>(1.f),std::bit_cast<int>(500.f),std::bit_cast<int>(1.6f));
    word view[8]{0,0,1280,800,0,0x3f800000}; sub_441EC0(a(cam),view);
    if (season) {
        sub_413300(m,a(cam),0);
        sub_457D40(packet);
        sub_457B80(packet,1);
    }
    word handle[2]{};
    alignas(16) float mat[16]{1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1};
    if(!sub_413D20(m,handle,slot,a(mat)))return 5;
    const bool flying=(id>=52 && id<=55) || id==72;
    std::vector<Sample> output;
    int peak=0;
    // 502580 stops the flurry emitter after 900 ms. The feint projectile
    // only lives between release and the opponent's reaction (502ED0).
    // 226/240 follow a moving platform for at most 3 x 300 ms (51C2C0).
    const bool descent=id==226 || id==240;
    const int ticks=season ? 720 : (id==194 || descent) ? 54 : id==200 ? 12 : flying ? 66 : 180;
    for (int tick=0;tick<ticks;tick++) {
        // 5882A3 -> 4134F0 -> 457BF0, component slot +34h. The cloud
        // emitter winds down while the new season is already on screen.
        if (id==26 && tick==60)
            for (word i=0;i<packet[27];i++) sub_46D3A0(ptr(ptr(packet[26])[i]));
        // A straight run in local +Z keeps world-space trails. Unity places
        // this moving frame on the live Hermite tangent of each shot.
        float z=0;
        if (flying) {
            if (!handle[0] || !handle[1]) return 6;
            auto basis=reinterpret_cast<float*>(sub_4134A0(handle));
            if (!basis) return 6;
            z=tick*(40.f/60.f);
            basis[14]=z;
        }
        sub_413300(m,a(cam),1.f/60);
        const int before=static_cast<int>(output.size());
        for (word index=0;index<packet[27];index++) {
            auto block=ptr(ptr(ptr(packet[26])[index])[32]);
            auto list=ptr(block[8]);
            for (word i=0;i<block[4];i++) collect(ptr(list[i]),tick,z,output);
        }
        int size=static_cast<int>(output.size())-before;
        if (season)
            std::stable_sort(output.begin()+before,output.end(),[](const Sample& lhs,const Sample& rhs){
                return lhs.position[2]<rhs.position[2];
            });
        if (size>peak) peak=size;
    }
    if (output.empty() || (season && output.back().tick==ticks-1)) return 7;
    word header[19]{0x32465853u,word(id),entry[1],word(output.size()),word(peak),60u};
    if (duel || season) {
        // Compare the original LINK entry before using cached frames from the base pack.
        header[6]=sourceTag;
    }
    auto target=fopen(argv[3],"wb");
    if (!target || fwrite(header,sizeof header,1,target)!=1 ||
        fwrite(output.data(),sizeof(Sample),output.size(),target)!=output.size() ||
        fclose(target)!=0) return 8;
    printf("Fx%02ld  first=%3d last=%3d peak=%3d quads=%zu\n",id,output.front().tick,output.back().tick,peak,output.size());
    return 0;
}
