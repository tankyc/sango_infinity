#define NOMINMAX
#include <windows.h>
#include "externs.h"
#include <algorithm>
#include <bit>
#include <cstdio>
#include <cstdlib>
#include <vector>
#include <unordered_map>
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

// The reference library leaves two force-field evaluators unresolved.
// 458C10 sums their outputs for effect135's two circling emitters. Keep the
// missing callbacks local to this tool, using the library's explicit-self ABI.
template<bool swirl>
static void field(void* object, float* out, const float* point) {
    const auto f=static_cast<const float*>(object);
    const auto axis=f+12;
    const double dx=double(point[0])-f[8], dy=double(point[1])-f[9], dz=double(point[2])-f[10];
    double x,y,z,w;
    if constexpr (swirl) { // 459220: axis cross displacement, stored as floats
        x=float(dz*axis[1]-dy*axis[2]);
        y=float(dx*axis[2]-dz*axis[0]);
        z=float(dy*axis[0]-dx*axis[1]);
        w=0;
    } else { // 458F90: remove the component parallel to the axis
        const double dot=float(dz)*double(axis[2])+dx*axis[0]+dy*axis[1];
        x=float(dx-dot*axis[0]);
        y=dy-double(float(dot))*axis[1];
        z=float(float(dz)-double(float(dot))*axis[2]);
        w=float(point[3]-f[11]);
    }
    const double r2=z*z+x*x+y*y;
    const double strength=f[25]/(r2>f[24] ? r2 : double(f[24]));
    out[0]=float(x*strength);
    out[1]=float(y*strength);
    out[2]=float(z*strength);
    out[3]=float(w*strength);
}

// Preserve the lifetime of each map-fire particle, including simultaneous
// births from the same emitter. Never write addresses into the Unity asset.
struct FireTracks {
    struct Live { int last,track; float key; };
    std::unordered_map<Ptr,Live> nodes;
    std::vector<unsigned short> index;
    word count=0;
    void add(Ptr node, int group, const Sample& s) {
        if (group<0 || group>=8) std::exit(13);
        // A free slot can be reused on the very next tick. These properties
        // are constant for one tongue, ember or lower flame respectively.
        float key=group==0 ? s.up[0] : group==1 ? s.width : group==6 ? s.position[0] : 0;
        auto& live=nodes[node];
        if (!live.track || live.last+1!=s.tick || live.key!=key)
            live.track=++count;
        live.last=s.tick;
        live.key=key;
        if (count>255) std::exit(13);
        index.push_back(static_cast<unsigned short>((group<<8)|live.track));
    }
    bool save(const char* path,word tag) const {
        word header[]{0x31544653u,tag,word(index.size()),count};
        auto file=fopen(path,"wb");
        if (!file) return false;
        bool ok=fwrite(header,sizeof header,1,file)==1 &&
            fwrite(index.data(),sizeof(unsigned short),index.size(),file)==index.size();
        printf("Fire tracks=%u\n",count);
        return fclose(file)==0 && ok;
    }
};
static void collect(Ptr def, int tick, float z, std::vector<Sample>& output,FireTracks* fire,int group=-1) {
    if ((def[1]&65535)==3) {
        // 45C6F0: use the unique template list, not the references in each
        // emitter. Two emitters are allowed to share one live particle list.
        for (word i=0;i<def[76];i++) collect(ptr(ptr(def[80])[i]),tick,z,output,fire,i);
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
            if (s.tint>>24 && s.width!=0 && s.height!=0) {
                output.push_back(s);
                if(fire) fire->add(node,group,s);
            }
        }
}
// 4FF730 sets up lanes 6/7. 4FC650 uses channel 1 of the current rider for
// both the offset and yaw. 460550 interpolates emissions within a tick, so
// simulating at the origin and moving the finished particles is not equivalent.
static void duelMatrix(int id,int side,float* mat) {
    alignas(16) static word scene[0x20000/4]{};
    word duel[0xa0/4]{};
    duel[0x9c/4]=a(scene);
    sub_4FC5B0(reinterpret_cast<void*>(sub_4085A0(scene,side*3,1)),6+side);
    sub_4FC600(reinterpret_cast<void*>(sub_4085E0(scene,side*3,1)),6+side);
    const int slot=id==213 ? 46 : id==202 ? 34+side : 2+side;
    sub_4FC650(duel,mat,side,0,slot);
}

// Store positions and axes in the same local frame used by the live renderer.
// Only positions have a translation. The row-vector basis is orthonormal.
static void localize(Sample& s,const float* mat) {
    auto inverse=[mat](float* v) {
        const float x=v[0], y=v[1], z=v[2];
        for (int i=0;i<3;i++)
            v[i]=x*mat[4*i]+y*mat[4*i+1]+z*mat[4*i+2];
    };
    for (int i=0;i<3;i++) s.position[i]-=mat[12+i];
    inverse(s.position);
    if (s.type>=2) { inverse(s.right); inverse(s.up); }
}

int main(int argc,char** argv) {
    if (argc!=4 && argc!=5) return 1;
    char* end=nullptr;
    const long id=strtol(argv[2],&end,10);
    if (end==argv[2] || *end) return 1;
    const bool paired=id==186 || id==202 || id==213;
    if (paired && argc==5 && std::strcmp(argv[4],"1")) return 1;
    const int side=paired ? argc-4 : -1;
    // Duel weapon ribbons (197) depend on live joints and are sampled in Unity.
    // 51AA70 and 51AF60: descent, impact, and platform collapse.
    const bool debate=id==220 || id==226 || id==232 || id==238 || id==240 || id==241;
    const bool hall=id==242 || id==243;
    const bool duel=(id>=185 && id<=217 && id!=197) || debate || hall;
    const bool season=(id>=0 && id<=3) || id==26;
    // 7774E0: portrait, three fire traps and two scheme captions.
    const bool cutIn=(id>=115 && id<=118) || id==121 || id==122;
    const bool fireball=id>=105 && id<=107;
    const int range=id==105 ? 3 : id==106 ? 5 : 4;
    const int cells=fireball && argc==5 ? atoi(argv[4]) : range;
    if (fireball && (cells<2 || cells>range)) return 1;
    const int arrival=(cells-1)*15;
    const bool scheme=id==13 || id==15 || fireball || id==108 || (id>=58 && id<=60) || (id>=62 && id<=64) ||
        id==68 || id==73 || id==75 || id==77 || id==79 || id==84 || id==86 || id==92;
    // Effect 157 (slot 79) is dispatched at the caster through 5899C0, but
    // its particles follow camera node 1. Bind the camera before spawning.
    const bool cameraSpace=season || cutIn || id==79;
    if (!cameraSpace && !duel && !scheme && (id<36 || id>88)) return 1;
    auto file=fopen(argv[1],"rb");
    if (!file) return 1;
    word entry[2]{};
    if (fseek(file,16+8*(125+id),SEEK_SET) || fread(entry,8,1,file)!=1 ||
        entry[1]<188 || entry[1]>0x100000 || fseek(file,entry[0],SEEK_SET)) return 1;
    std::vector<char> data(entry[1]);
    if (fread(data.data(),data.size(),1,file)!=1 || std::memcmp(data.data(),"KSEF0131",8)) return 1;
    fclose(file);
    word sourceTag=2166136261u;
    if (duel || cameraSpace || scheme)
        for (unsigned char byte:data) sourceTag=(sourceTag^byte)*16777619u;
    PlatformRelocateFunctionPointers();
    InitStaticObjects();
    InitRenderObjects();
    if (id==58) {
        // 795030 + 12 * field type, called by 4610F0 via descriptor slot 0.
        off_795028[2+3*4]=reinterpret_cast<word>(&field<false>);
        off_795028[2+3*6]=reinterpret_cast<word>(&field<true>);
    }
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
    if (cutIn) {
        // 413790, group 3. Bind the final WFTX page before any emitters run.
        word message[]{14,4,32,0};
        sub_457FD0(packet,-28154,message);
    }
    alignas(16) float cam[128]{},eye[]{0,64,76,1},aim[]{0,0,0,1};
    if (cameraSpace) {
        eye[1]=eye[2]=0;
        aim[2]=-100;
    }
    sub_441F60(a(cam),a(eye),a(aim),std::bit_cast<int>(1.f),std::bit_cast<int>(500.f),std::bit_cast<int>(1.6f));
    word view[8]{0,0,1280,800,0,0x3f800000}; sub_441EC0(a(cam),view);
    if (cameraSpace) {
        sub_413300(m,a(cam),0);
        sub_457D40(packet);
        sub_457B80(packet,1);
    }
    word handle[2]{};
    alignas(16) float mat[16]{1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1};
    if (side>=0) duelMatrix(id,side,mat);
    if(!sub_413D20(m,handle,slot,a(mat)))return 5;
    // 565AC0 moves effect 73 with the formation. Sample at the origin so
    // Unity can replay its page 3 rings at their actual spawn positions.
    const bool flying=(id>=52 && id<=55) || id==72;
    std::vector<Sample> output;
    FireTracks fire;
    int peak=0;
    // 502580 stops the flurry emitter after 900 ms. The feint projectile
    // only lives between release and the opponent's reaction (502ED0).
    // 226/240 follow a moving platform for at most 3 x 300 ms (51C2C0).
    const bool descent=id==226 || id==240;
    // 4FF1B0 holds slots 39/48 until 4FF500 releases both handles.
    // 205 emits in one-second batches with overlapping two-second tails.
    // 215 stops immediately, so cache its start and a steady second.
    const bool specialMenu=id==205 || id==215;
    const int releaseTick=id==205 ? 60 : 120;
    // 588970 / 648FC0 waits for the next command, not the last visible
    // particle. Preserve the fade after the 90/60-frame blocking interval.
    const int ticks=season ? 720 : hall ? 600 : (cutIn || scheme || specialMenu) ? 360 :
        (id==194 || descent) ? 54 : id==200 ? 12 : flying ? 66 : 180;
    for (int tick=0;tick<ticks;tick++) {
        if (specialMenu && tick==releaseTick) {
            if (!handle[1]) return 6;
            sub_413470(handle[1]);
        }
        // 5882A3 -> 4134F0 -> 457BF0, component slot +34h. The cloud
        // emitter winds down while the new season is already on screen.
        if (id==26 && tick==60)
            for (word i=0;i<packet[27];i++) sub_46D3A0(ptr(ptr(packet[26])[i]));
        // A straight run in local +Z keeps world-space trails. Unity places
        // this moving frame on the live Hermite tangent of each shot.
        float z=0;
        if (fireball) {
            // 596820 -> 561593 -> 443550. Sample from the first rolling
            // cell in local +Z. Detached embers retain their previous positions.
            const float t=std::min(1.f,float(tick)/arrival);
            z=20.f*((cells-1)*t*t*(3-2*t)+t*(2*t*t-3*t+1));
            if (tick<arrival) {
                auto basis=reinterpret_cast<float*>(sub_4134A0(handle));
                if (!basis) return 6;
                basis[14]=z;
            } else if (tick==arrival) {
                sub_413470(handle[1]);
            }
        } else if (flying) {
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
            for (word i=0;i<block[4];i++) collect(ptr(list[i]),tick,z,output,id==13 ? &fire : nullptr);
        }
        int size=static_cast<int>(output.size())-before;
        if (cameraSpace)
            std::stable_sort(output.begin()+before,output.end(),[](const Sample& lhs,const Sample& rhs){
                return lhs.position[2]<rhs.position[2];
            });
        if (size>peak) peak=size;
    }
    if (output.empty() || ((season || cutIn || fireball || specialMenu) && output.back().tick==ticks-1)) return 7;
    if (side>=0) for (auto& s:output) localize(s,mat);
    word header[19]{0x32465853u,word(id),entry[1],word(output.size()),word(peak),60u};
    if (paired) header[7]=side+1;
    if (duel || cameraSpace || scheme) {
        // Compare the original LINK entry before using cached frames from the base pack.
        header[6]=sourceTag;
        if(fireball) header[7]=cells;
    }
    if (id==13 && argc==5 && !fire.save(argv[4],sourceTag)) return 13;
    auto target=fopen(argv[3],"wb");
    if (!target || fwrite(header,sizeof header,1,target)!=1 ||
        fwrite(output.data(),sizeof(Sample),output.size(),target)!=output.size() ||
        fclose(target)!=0) return 8;
    printf("Fx%02ld  first=%3d last=%3d peak=%3d quads=%zu\n",id,output.front().tick,output.back().tick,peak,output.size());
    return 0;
}
