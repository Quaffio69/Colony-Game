namespace ColonyGame.UI;

/// <summary>
/// The portrait shaders (docs/design/people.md, Faces; ported from <c>.claude/dwarf_face_handoff.md</c>), run as compute on
/// a local RenderingDevice by <see cref="FacePainter"/>. A head shader raymarches a head from a face's numbers into three
/// images (normal and material, light strand depth and flow, the eye zone); each look has its own <c>map</c> (the shapes)
/// and <c>paint</c> (eyes, lashes, scars, paint drawn on), sharing the rest. Then the look shader (<see cref="LookCode"/>)
/// draws every cell as one character. GL's convention throughout: an image's row 0 is the bottom of the head picture; the
/// look shader writes its output top row first.
/// </summary>
internal static partial class FaceShaders
{
    /// <summary>A look's head shader, whole.</summary>
    public static string Head(string look) => HeadTop + look switch
    {
        "aliens" => Aliens,
        "kaijin" => Kaijin,
        "homunculi" => Homunculi,
        "pips" => Pips,
        "kani" => Kani,
        _ => Dwarves,
    } + HeadMain;

    // ---- Shared by every head: bindings, material ids, shape helpers --------------------------------------------------

    private const string HeadTop = @"#version 450
layout(local_size_x=8,local_size_y=8,local_size_z=1) in;
layout(set=0,binding=0,rgba8) uniform restrict writeonly image2D O0; // view normal.xyz*.5+.5, material id/255
layout(set=0,binding=1,rgba8) uniform restrict writeonly image2D O1; // light, strand detail, depth, flow angle/pi
layout(set=0,binding=2,rgba8) uniform restrict writeonly image2D O2; // eye zone, wrapped glyph pixel, wrapped cell, 1
layout(set=0,binding=3,std430) restrict readonly buffer Params { float G[]; }; // the face's numbers, then the pass's
#define uRes vec2(G[64],G[65])
#define uOff vec2(G[66],G[67])
#define uCell vec2(G[68],G[69])
#define uGlyph vec2(G[70],G[71])
#define uYaw G[72]
#define uPitch G[73]
#define uAspect G[74]
#define uZoom G[75]
#define uZero int(G[76])
#define uSize ivec2(int(G[77]+.5),int(G[78]+.5))
#define uCentre vec3(G[79],G[80],G[81])

// material ids
#define SKIN 1.
#define BEARD 2.
#define BROW 3.
#define TASH 4.
#define HAIR 5.
#define EYE 6.
#define LIP 7.
#define METAL 8.
#define CLOTH 9.
#define FUR 10.
#define HORN 11.
#define GEM 12.
#define PUPIL 13.
#define IRIS 14.
#define PAINT 15.
#define SCAR 16.
#define GLINT 17.
#define LASH 18.
#define GILL 19.
#define GLOW 20.
#define PALE 21.
#define SOOT 22.
#define RUNE 23.

float ID; vec3 DIR;
float sat(float x){return clamp(x,0.,1.);}
float sm(float a,float b,float k){float h=max(k-abs(a-b),0.)/k;return min(a,b)-h*h*k*.25;}
float sx(float a,float b,float k){return -sm(-a,-b,k);}
float ell(vec3 p,vec3 r){float k=length(p/r);return k*(k-1.)/max(length(p/(r*r)),1e-4);}
float seg(vec3 p,vec3 a,vec3 b,float ra,float rb){vec3 pa=p-a,ba=b-a;float h=sat(dot(pa,ba)/dot(ba,ba));return length(pa-ba*h)-mix(ra,rb,h);}
float torus(vec3 p,float R,float r){return length(vec2(length(p.xy)-R,p.z))-r;}
// real three-strand plait: each strand follows (sin t, sin 2t) a third of a turn apart
float braid(vec3 p,vec3 a,vec3 b,float r){
  vec3 pa=p-a,ba=b-a;float L=length(ba),h=sat(dot(pa,ba)/(L*L));vec3 c=pa-ba*h;
  float t=h*L/r*1.35,R=r*mix(1.,.62,h);
  float d=length(c-R*vec3(sin(t)*.62,0,sin(2.*t)*.36))-R*.5;
  d=min(d,length(c-R*vec3(sin(t+2.094)*.62,0,sin(2.*t+4.189)*.36))-R*.5);
  d=min(d,length(c-R*vec3(sin(t+4.189)*.62,0,sin(2.*t+8.378)*.36))-R*.5);
  return d*.8;
}
void U(inout float d,float e,float id,vec3 dir){if(e<d){d=e;ID=id;DIR=dir;}}
bool is(float g,int k){return int(g+.5)==k;}
float hash(vec3 p){p=fract(p*.3183+.1);p*=17.;return fract(p.x*p.y*p.z*(p.x+p.y+p.z));}
float noise(vec3 x){vec3 i=floor(x),f=fract(x);f=f*f*(3.-2.*f);
  return mix(mix(mix(hash(i),hash(i+vec3(1,0,0)),f.x),mix(hash(i+vec3(0,1,0)),hash(i+vec3(1,1,0)),f.x),f.y),
             mix(mix(hash(i+vec3(0,0,1)),hash(i+vec3(1,0,1)),f.x),mix(hash(i+vec3(0,1,1)),hash(i+vec3(1,1,1)),f.x),f.y),f.z);}
float ln(vec2 p,vec2 a,vec2 b){vec2 pa=p-a,ba=b-a;return length(pa-ba*sat(dot(pa,ba)/dot(ba,ba)));}
// dots on a surface: 1 inside a dot of a jittered grid of cells (k cells a unit), some cells empty
float dots(vec3 p,float k,float fill,float r){vec3 c=floor(p*k);vec3 f=fract(p*k)-.5;float h=hash(c+7.3);
  return h<fill&&length(f-(vec3(hash(c+1.1),hash(c+2.2),hash(c+3.3))-.5)*.4)<r?1.:0.;}
";

    // ---- Shared by every head: the march, the light, the outputs -------------------------------------------------------

    private const string HeadMain = @"
void store(ivec2 at,vec4 a,vec4 b,vec4 c){imageStore(O0,at,a);imageStore(O1,at,b);imageStore(O2,at,c);}
void main(){
  ivec2 gid=ivec2(gl_GlobalInvocationID.xy);
  if(gid.x>=uSize.x||gid.y>=uSize.y)return;
  vec2 fc=vec2(gid)+.5;
  vec2 uv=(fc+uOff-.5*uRes)*vec2(uAspect,1)/uRes.y*uZoom;
  float cy=cos(uYaw),sy=sin(uYaw),cp=cos(uPitch),sp=sin(uPitch);
  vec3 fw=-vec3(sy*cp,sp,cy*cp),rt=vec3(cy,0,-sy),up=cross(rt,fw);
  vec3 c=uCentre,ro=c+rt*uv.x+up*uv.y-fw*3.;
  float t=.8,d=0.;bool hit=false;
  for(int i=uZero;i<110;i++){d=map(ro+fw*t);if(d<.004){hit=true;break;}t+=d*.78;if(t>5.6)break;}
  if((!hit&&d>.02)||t>5.6){store(gid,vec4(.5,.5,1,0),vec4(0,0,1,0),vec4(0,0,0,1));return;}
  vec3 p=ro+fw*t;
  // ---- wrapped characters ----
  vec2 wpx=vec2(0),wcell=vec2(0);
  if(uCell.x>0.){
    const float RR=.95;vec3 ax=vec3(0,0,-.12);
    vec3 n0=vec3(0),q=p-ax,s=p;float r=max(length(q.xz),.02),th=atan(q.x,q.z);
    vec3 er=vec3(q.x,0,q.z)/r,et=vec3(q.z,0,-q.x)/r,mv=er;
    int chart=0;float sg=1.;vec2 c0=vec2(0);
    for(int i=uZero;i<9;i++){
      vec3 e=.5773*(2.*vec3(float(((i+3)>>1)&1),float((i>>1)&1),float(i&1))-1.);
      float m=map(i<4?p+e*.02:s);
      if(i<4){n0+=e*m;
        if(i==3){
          n0=normalize(n0);float nr=abs(dot(n0,er)),nt=dot(n0,et),ny=n0.y;
          vec2 w;
          if(abs(ny)>.74){chart=2;sg=sign(ny);w=vec2(q.x,-q.z*sg);}
          else if(abs(nt)>max(nr,.60)*1.15){chart=1;sg=sign(nt);w=vec2(-r*sg,p.y);}
          else w=vec2(th*RR,p.y);
          w=w/uCell+64.;wcell=floor(w);vec2 f=w-wcell;
          wpx=vec2(floor(f.x*uGlyph.x),uGlyph.y-1.-floor(f.y*uGlyph.y));
          c0=(wcell+.5-64.)*uCell;
          if(chart==0){float a=c0.x/RR;mv=vec3(sin(a),0,cos(a));s=ax+mv*r+vec3(0,c0.y,0);}
          else if(chart==1){float rr=-c0.x*sg;s=ax+er*rr+vec3(0,c0.y,0);mv=et*sg;}
          else{s=vec3(c0.x,p.y,ax.z-c0.y*sg);mv=vec3(0,sg,0);}
        }
      }else{ if(i==8){if(abs(m)<.03&&length(s-p)<uCell.y*2.2)p=s;}else s-=mv*clamp(m,-.08,.08); }
    }
    if(chart==1)wcell.x+=5.;if(chart==2)wcell+=vec2(9.,3.);
  }
  map(p);float id=ID;vec3 dir=DIR;
  // light is fixed to the camera, so every angle is lit from the same side
  vec3 Lv=normalize(rt*-.62+up*.62-fw*.62);
  // one loop, one map: normal (0-3), ambient occlusion (4-7) and soft shadow (8-15)
  vec3 N=vec3(0);float ao=0.,sh=1.;
  for(int i=uZero;i<16;i++){
    vec3 e=.5773*(2.*vec3(float(((i+3)>>1)&1),float((i>>1)&1),float(i&1))-1.);
    float h=i<8?.05+.10*float(i-4):.07+.10*float(i-8);
    float m=map(i<4?p+e*.006:i<8?p+N*h:p+N*.03+Lv*h);
    if(i<4){N+=e*m;if(i==3)N=normalize(N);}
    else if(i<8)ao+=(h-m)*(1.-.18*float(i-4));
    else sh=min(sh,.5+4.*m/h);
  }
  ao=sat(1.-1.15*ao);sh=mix(.38,1.,sat(sh));
  // strand detail: noise stretched along the hair flow
  float str=.5;bool hairy=id>=BEARD&&id<=HAIR||id==FUR||id==GILL;
  if(hairy){
    vec3 f=normalize(dir+1e-4),a=normalize(cross(f,abs(f.y)<.9?vec3(0,1,0):vec3(0,0,1))),b=cross(f,a);
    vec3 s3=vec3(dot(p,f)*2.2,dot(p,a)*17.,dot(p,b)*17.);
    str=noise(s3)*.65+noise(s3*vec3(1.7,2.1,2.1)+9.)*.35;
    N=normalize(N+(a*(noise(s3+3.)-.5)+b*(noise(s3+7.)-.5))*.75);
  }else if(id==CLOTH||id==HORN||id==PALE)str=noise(p*vec3(9.,26.,9.));
  else if(id==METAL)str=noise(p*16.);
  else if(id==SKIN)str=noise(p*13.);
  float dif=sat(dot(N,Lv)),rim=pow(sat(1.-dot(N,-fw)),3.)*sat(dot(N,rt)*.8+.35);
  float spc=pow(sat(dot(reflect(fw,N),Lv)),id==METAL||id==GEM?14.:22.);
  float l=.20+.80*dif*sh+.30*rim+spc*(id==METAL||id==GEM?.7:id==SKIN?SHEEN:.12)+.08*N.y;
  l*=mix(.45,1.,ao);if(id==METAL)l*=.84;
  if(hairy)l*=.62+.76*str;
  bool zone=paint(p,N,id,l,str);
  if(id==GLOW||id==RUNE)l=max(l*.35+.72,.9);
  // flow direction on screen
  dir=dir-N*dot(dir,N);
  float fa=atan(dot(dir,up),dot(dir,rt));fa=fract(fa/3.14159+2.);
  store(gid,vec4(vec3(dot(N,rt),dot(N,up),dot(N,-fw))*.5+.5,id/255.),vec4(sat(l),sat(str),sat((t-.8)/4.8),fa),
    vec4(zone?1.:0.,(wpx.x+8.*wpx.y)/255.,(mod(wcell.x,16.)+16.*mod(wcell.y,16.))/255.,1));
}
";

    // ---- Dwarves: the handoff's head, less its headgear and plate, plus a few of our own ----------------------------------

    private const string Dwarves = @"
#define g_soft G[0]
#define g_headW G[1]
#define g_headH G[2]
#define g_jaw G[3]
#define g_chin G[4]
#define g_cheek G[5]
#define g_age G[6]
#define g_lip G[7]
#define g_smile G[8]
#define g_eyeSize G[9]
#define g_eyeSpace G[10]
#define g_lid G[11]
#define g_eyeTilt G[12]
#define g_earSize G[13]
#define g_earPoint G[14]
#define g_noseLen G[15]
#define g_noseBulb G[16]
#define g_noseWide G[17]
#define g_noseHook G[18]
#define g_noseBend G[19]
#define g_browThick G[20]
#define g_browFlare G[21]
#define g_browAngry G[22]
#define g_browCock G[23]
#define g_tash G[24]
#define g_tashSize G[25]
#define g_beard G[26]
#define g_beardLen G[27]
#define g_beardWide G[28]
#define g_hair G[29]
#define g_hairLen G[30]
#define g_hairline G[31]
#define g_collar G[33]
#define g_scar G[34]
#define g_paint G[35]
#define g_noseRing G[36]
#define g_earRing G[37]
#define g_patch G[38]
#define SHEEN .20

float head(vec3 q,float grow){
  return ell(q-vec3(0,.30,-.12),vec3(.84*g_headW,.74*g_headH,.92)+grow);
}
float map(vec3 p){
  float side=p.x<0.?-1.:1.;
  vec3 q=vec3(abs(p.x),p.yz);
  float W=g_headW,F=g_soft,J=g_jaw;
  ID=0.;DIR=vec3(0,-1,0);
  float d=1e5;
  // ---- skin ----
  float s=head(q,0.);
  s=sm(s,ell(q-vec3(0,-.32,.12),vec3(.68*J,.58,.70)),.25);
  s=sm(s,length(q-vec3(.07,-.70,.60))-.17*g_chin,.22);
  s=sm(s,length(q-vec3(.43*W,-.08,.56))-(.17+.12*g_cheek),.16);
  s=sm(s,seg(q,vec3(.06,.29,.80),vec3(.50*W,.30,.56),.12-.05*F,.10-.03*F),.12);
  s=sx(s,-(length(q-vec3(.30*g_eyeSpace,.09,1.00))-.235),.10);
  // nose
  vec3 tip=vec3(g_noseBend*.16,-.15-.12*g_noseHook,.92+.24*g_noseLen);
  vec3 mid=vec3(g_noseBend*-.07,.08,.86+.13*g_noseHook+.08*g_noseLen);
  float n=seg(p,vec3(0,.27,.78),mid,.085,.10*g_noseWide);
  n=sm(n,seg(p,mid,tip,.10*g_noseWide,.12*g_noseBulb),.06);
  n=sm(n,ell(p-tip,vec3(.19*g_noseWide,.155,.165)*g_noseBulb),.07);
  vec3 wq=vec3(abs(p.x-tip.x),p.y-tip.y,p.z);
  n=sm(n,length(wq-vec3(.155*g_noseWide*g_noseBulb,-.03,.86))-.095*g_noseWide,.05);
  n=sx(n,-(length(wq-vec3(.085*g_noseWide,-.15*g_noseBulb,tip.z-.03))-.045),.03);
  s=sm(s,n,.07);
  // mouth line
  s=sx(s,-seg(q,vec3(0,-.475,.86),vec3(.24,-.50+g_smile*.07,.74),.022,.01),.03);
  // eyes and lids
  vec3 ec=vec3(.30*g_eyeSpace,.09,.64);float er=.165*g_eyeSize;vec3 er3=q-ec;
  float open=er*(.70-.34*g_lid);
  float lid=max(length(er3)-er-.028,open-abs(er3.y+er3.x*g_eyeTilt*.5+.018));
  s=sm(s,lid,.035);
  // ears
  vec3 ep=q-vec3(.84*W,.05,-.10);ep.xz=mat2(.88,.47,-.47,.88)*ep.xz;
  float ea=ell(ep,vec3(.075,.21,.15)*g_earSize);
  ea=sm(ea,seg(ep,vec3(0,.08,-.02),vec3(.06,.18+.34*g_earPoint,-.14),.07,.03),.09);
  ea=sx(ea,-ell(ep-vec3(.07,.02,.03),vec3(.06,.12,.08)*g_earSize),.04);
  s=sm(s,ea,.05);
  s=sm(s,seg(p,vec3(0,-.6,-.12),vec3(0,-1.6,-.2),.54-.10*F,.62-.12*F),.15);
  U(d,s,SKIN,vec3(0,-1,0));
  U(d,length(er3)-er,EYE,vec3(1,0,0));
  float lp=ell(q-vec3(0,-.55,.785),vec3(.19,.045+.035*g_lip,.075+.03*g_lip));
  lp=min(lp,ell(q-vec3(.07,-.455,.80),vec3(.13,.025+.03*g_lip,.06+.03*g_lip)));
  U(d,lp,LIP,vec3(1,0,0));

  // hair grooves shared by every hairy part
  float gv=sin(p.x*23.+2.*sin(p.y*4.))*.012+sin(p.x*9.+p.z*7.+1.5*sin(p.y*2.6))*.018;
  float gh=sin(p.y*30.+p.x*9.)*.012;
  // ---- brows ----
  float bt=g_browThick*.115,ang=g_browAngry*.10,ra=(side*g_browCock)*.09;
  vec3 b0=vec3(.10,.27-ang+ra*.4,.90),b1=vec3(.38,.36+ra,.83),b2=vec3(.60+.26*g_browFlare,.33+.20*g_browFlare+ra,.70);
  float br=sm(seg(q,b0,b1,bt*.8,bt*1.1),seg(q,b1,b2,bt*1.1,bt*.30),.05)+gh+.009*sin(q.x*30.+q.y*20.);
  if(g_browThick>.12)U(d,br,BROW,normalize(vec3(side,.35+.6*g_browFlare,-.2)));
  // ---- moustache ----
  if(g_tash>.5){
    float k=g_tashSize;vec3 a=vec3(.05,-.36,.93),b,c,e;vec3 r=vec3(.13,.16,.12)*k;
    if(is(g_tash,1)){b=vec3(.24,-.40,.88);c=vec3(.42,-.54,.80);e=vec3(.52,-.74,.70);r=vec3(.15,.20,.17)*k;}
    else if(is(g_tash,2)){b=vec3(.30,-.44,.87);c=vec3(.46,-.80,.90);e=vec3(.52,-1.15-.35*k,.95);}
    else if(is(g_tash,3)){b=vec3(.34,-.50,.88);c=vec3(.74,-.46,.84);e=vec3(1.02,-.08,.76);}
    else if(is(g_tash,5)){b=vec3(.28,-.42,.90);c=vec3(.54,-.47,.84);e=vec3(.66,-.30,.78);r=vec3(.12,.11,.075)*k;}
    else{b=vec3(.30,-.44,.88);c=vec3(.46,-.62,.90);e=vec3(.50,-.72,.94);}
    float m=sm(seg(q,a,b,r.x,r.y),seg(q,b,c,r.y,r.z),.06);
    m=sm(m,seg(q,c,e,r.z,.02+.05*step(3.5,g_tash)),.05)+(is(g_tash,3)?gh:gh*.5+gv*.5);
    vec3 md=q.x<b.x?b-a:q.x<c.x||q.y>c.y?c-b:e-c;
    U(d,m,TASH,normalize(md*vec3(side,1,1)));
    if(is(g_tash,5))U(d,torus((q-e-vec3(-.07,.04,0)).xyz,.06*k,.032*k)+gh*.5,TASH,vec3(0,1,0));
    if(is(g_tash,4)){
      vec3 f=vec3(.54,-1.15-.35*k,1.04);
      U(d,braid(q,e,f,.12*k),TASH,vec3(0,-1,0));
      U(d,seg(q,f+vec3(0,.02,0),f+vec3(0,-.08,0),.075,.075),METAL,vec3(1,0,0));
      U(d,seg(q,f+vec3(0,-.09,0),f+vec3(0,-.26,0),.06,.02),TASH,vec3(0,-1,0));
    }
  }
  // ---- beard ----
  if(g_beard>.5){
    float L=g_beardLen,B=g_beardWide;bool st=is(g_beard,1);
    float th=st?.055:.20;
    float sh=ell(q-vec3(0,-.42,.14),vec3(.68*J,.52,.70)+th);
    sh=sx(sh,q.y+.03+.40*smoothstep(.15,.78,q.z),.06);
    sh=sx(sh,-ell(q-vec3(0,-.47,.95),vec3(.23,.12,.25)),.05);
    sh=max(sh,-.05-q.z*.9-.25*q.x);
    float m=sh,bd=1e5;vec3 e1=vec3(0),e2=vec3(0);float br1=0.,br2=0.;
    vec3 z=vec3(q.xy,q.z*1.25);
    if(is(g_beard,2))m=sm(m,seg(z,vec3(0,-.80,.78),vec3(0,-1.15-.60*L,1.08),.60*B,.20),.2);
    if(is(g_beard,3))m=sm(m,seg(z,vec3(0,-.80,.76),vec3(0,-1.35-.75*L,1.12),.60*B,.40*B),.2);
    if(is(g_beard,4)){m=sm(m,seg(z,vec3(.18,-.80,.78),vec3(.48*B,-1.35-.60*L,1.15),.44*B,.05),.12);}
    if(is(g_beard,5)){m=sm(m,seg(z,vec3(0,-.78,.80),vec3(0,-1.10,1.12),.56*B,.18),.18);e1=vec3(0,-1.40-.45*L,1.06);br1=.25;bd=braid(p,vec3(0,-1.0,.95),e1,br1);}
    if(is(g_beard,6)){m=sm(m,seg(z,vec3(0,-.76,.76),vec3(0,-1.0,1.0),.60*B,.42*B),.18);e1=vec3(0,-1.42-.42*L,1.02);br1=.19;bd=braid(p,vec3(0,-1.05,.98),e1,br1);
      e2=vec3(.50*B,-1.28-.4*L,.92);br2=.16;bd=min(bd,braid(q,vec3(.42*B,-.92,.84),e2,br2));}
    if(is(g_beard,7)){m=sx(m,.34-q.x+.25*(q.y+.5),.08);e2=vec3(.56*J,-1.15-.5*L,.86);br2=.17;bd=braid(q,vec3(.60*J,-.62,.56),e2,br2);}
    if(is(g_beard,8)){m=sm(m,ell(z-vec3(0,-1.0-.22*L,.80),vec3(.84*B,.52+.24*L,.64)),.24);m+=.03*sin(p.x*13.+p.y*9.)*sin(p.y*11.+p.z*5.);}
    U(d,m+(st?gv*.3:gv),BEARD,vec3(p.x*.35,-1,.1));
    if(!st)U(d,bd,BEARD,vec3(sin(p.y*20.)*.8,-1,0));
    if(br1>0.){U(d,seg(p,e1+vec3(0,.05,0),e1-vec3(0,.05,0),br1*.72,br1*.72),METAL,vec3(1,0,0));U(d,seg(p,e1-vec3(0,.1,0),e1-vec3(0,.32,-.02),br1*.62,.03)+gv*.5,BEARD,vec3(0,-1,0));}
    if(br2>0.){U(d,seg(q,e2+vec3(0,.04,0),e2-vec3(0,.04,0),br2*.75,br2*.75),METAL,vec3(1,0,0));U(d,seg(q,e2-vec3(0,.08,0),e2-vec3(0,.26,0),br2*.6,.02)+gv*.5,BEARD,vec3(0,-1,0));}
  }
  // ---- head hair ----
  vec3 back=vec3(p.x*.4,-.25+p.y*.2,-1);
  if(g_hair>.5){
    bool falls=is(g_hair,2)||is(g_hair,8);
    float th=is(g_hair,1)?.045:is(g_hair,3)||is(g_hair,4)?.03:is(g_hair,8)?.15:.085;
    float c=head(q,th);
    float hl=(p.z*.9-p.y*.72)-.10+.22*g_hairline+.16*smoothstep(.0,.5,q.x)-.10*smoothstep(.45,.8,q.x)+.030*sin(p.x*21.+1.)+.018*sin(p.x*47.);
    c=sx(c,hl*.86,.10);
    c=max(c,-p.y-.20-(falls?.35:0.));
    c=max(c,-length(ep)+.20*g_earSize);
    if(is(g_hair,2)){
      c=sm(c,ell(p-vec3(0,-.35-.25*g_hairLen,-.52),vec3(.84*W,.75+.4*g_hairLen,.48)),.2);
      c=sm(c,seg(q,vec3(.76*W,.30,-.02),vec3(.86,-.75-.6*g_hairLen,.16),.16,.05),.1);
    }
    if(is(g_hair,8)){
      c=sm(c,ell(p-vec3(0,-.25-.2*g_hairLen,-.45),vec3(1.02*W,.86+.35*g_hairLen,.64)),.25);
      c=sm(c,seg(q,vec3(.80*W,.35,-.02),vec3(1.0,-.62-.5*g_hairLen,.10),.22,.10),.12);
      c+=.035*sin(p.x*11.+p.y*7.)*sin(p.z*9.+p.y*5.);
    }
    U(d,c+(falls?gv:gv*.4),HAIR,falls&&p.y<.3?vec3(p.x*.2,-1,-.2):back);
    if(is(g_hair,3)){
      float m=ell(p-vec3(0,.42,-.22),vec3(.16,.82+.20*g_hairLen,1.0));
      m=max(m,hl*.8-.12);m+=sin(p.z*17.+p.y*6.)*.022;
      U(d,m,HAIR,normalize(vec3(0,p.y-.3,p.z+.2)));
    }
    if(is(g_hair,4)){
      vec3 k=vec3(0,.92,-.44);
      U(d,seg(p,k,k+vec3(0,.24,-.13),.13,.12)+gv*.5,HAIR,vec3(0,1,-.4));
      U(d,seg(p,k+vec3(0,.12,-.06),k+vec3(0,.18,-.10),.16,.16),METAL,vec3(1,0,0));
      float t=sm(seg(p,k+vec3(0,.24,-.13),k+vec3(0,.32,-.42),.13,.19),seg(p,k+vec3(0,.32,-.42),k+vec3(0,.02-.6*g_hairLen,-.72),.19,.04),.1);
      U(d,t+gv,HAIR,vec3(0,.2,-1));
    }
    if(is(g_hair,5)){
      vec3 a=vec3(.80*W,.18,.16),b=vec3(.74,-.95-.55*g_hairLen,.50);
      U(d,braid(q,a,b,.155),HAIR,vec3(sin(p.y*20.)*.8,-1,0));
      U(d,seg(q,b+vec3(0,.04,0),b-vec3(0,.05,0),.115,.115),METAL,vec3(1,0,0));
      U(d,seg(q,b-vec3(0,.1,0),b-vec3(0,.34,0),.10,.02)+gv*.5,HAIR,vec3(0,-1,0));
    }
    if(is(g_hair,6)){
      vec3 k=q-vec3(.70*W,.80,-.22);
      U(d,length(k)-.27-.03*g_hairLen+sin(atan(k.y,k.z)*3.+length(k.yz)*26.)*.02,HAIR,vec3(-k.y,k.x,0));
    }
    if(is(g_hair,7)){
      vec3 k=p-vec3(0,.62,-.12);k.yz=mat2(.95,-.30,.30,.95)*k.yz;
      float a=atan(k.x,k.z),R=.74*W,rr=length(k.xz)-R,t=a*9.;
      float m=length(vec2(rr-sin(t)*.06,k.y-sin(2.*t)*.04))-.085;
      m=min(m,length(vec2(rr-sin(t+2.094)*.06,k.y-sin(2.*t+4.189)*.04))-.085);
      m=min(m,length(vec2(rr-sin(t+4.189)*.06,k.y-sin(2.*t+8.378)*.04))-.085);
      U(d,m*.75,HAIR,vec3(k.z,sin(a*18.)*.6,-k.x));
      U(d,length(p-vec3(0,.25,-1.05))-.30+gv,HAIR,back);
    }
  }
  // ---- small metal ----
  if(g_noseRing>.5)U(d,torus((p-tip-vec3(0,-.17*g_noseBulb,-.01)),.075,.022),METAL,vec3(1,0,0));
  if(g_earRing>.5)U(d,torus((q-vec3(.92*W,-.24*g_earSize,-.10)).zyx,.09,.026),METAL,vec3(1,0,0));
  if(g_patch>.5){
    U(d,max(length((p-vec3(-.30*g_eyeSpace,.10,.72))*vec3(1,.95,1.2))-.235,-p.z+.70),HORN,vec3(1,0,0));
    U(d,max(head(q,.10),abs(p.y-.34-p.x*.45)-.03),HORN,vec3(1,.4,0));
  }
  // ---- shoulders ----
  float bod=ell(p-vec3(0,-1.98,-.18),vec3(1.50-.2*F,.72,.66));
  U(d,bod+sin(p.x*6.+p.y*5.)*.012,CLOTH,vec3(1,-.5,0));
  vec3 cp=p-vec3(0,-1.27,-.14);cp.yz=mat2(.96,-.28,.28,.96)*cp.yz;
  float R=length(cp.xz*vec2(.92,1.));
  if(is(g_collar,0)){U(d,(length(vec2(R-.62,cp.y*.8+.03*sin(atan(cp.x,cp.z)*3.)))-.20+sin(cp.y*24.+p.x*4.)*.016)*.9,CLOTH,vec3(1,.1,0));}
  if(is(g_collar,1)){float a=atan(cp.x,cp.z);U(d,(length(vec2(R-.76,cp.y*.95))-.26+sin(a*31.+sin(cp.y*13.)*2.)*.022+sin(a*11.+cp.y*15.)*.03)*.75,FUR,vec3(p.x*.7,-1,0));}
  return d;
}

bool paint(vec3 p,vec3 N,inout float id,inout float l,inout float str){
  vec3 q=vec3(abs(p.x),p.yz);
  vec3 e=q-vec3(.30*g_eyeSpace,.09,.64);float er=.165*g_eyeSize,open=er*(.70-.34*g_lid);
  float ly=e.y+e.x*g_eyeTilt*.5+.018,r3=length(e);          // height within the lid opening
  if(id==EYE){
    float R=.098*g_eyeSize;vec2 c2=e.xy-vec2(0,-.012);float r=length(c2);
    vec2 gl=vec2(p.x-(p.x<0.?-1.:1.)*.30*g_eyeSpace,e.y)-vec2(-.036,.030)*g_eyeSize; // glint on the same side in both eyes
    l=.96-.30*smoothstep(.45,1.,abs(e.x)/er);
    if(e.z>0.){
      if(r<R){
        id=IRIS;float a=atan(c2.y,c2.x);
        l=.50+.30*smoothstep(.3,-1.,c2.y/R)+.16*sin(a*13.)*smoothstep(.35,.7,r/R);
        if(r>R*.80)l*=.42;                                      // dark ring round the iris
        if(r<R*.44)id=PUPIL;
      }
      if(length(gl)<.024*g_eyeSize)id=GLINT;
    }
    if(id!=GLINT)l*=mix(.45,1.,smoothstep(0.,open*.55,open-ly)); // upper lid shadow
    str=.5;
  }
  if(id==SKIN&&r3<er+.060&&e.z>0.){
    if(ly>0.&&ly<open+.030-.012*step(e.x,0.)&&abs(e.x)<er*.93)id=LASH;                              // upper lash line
    else if(ly<0.&&ly>-open-.016)l*=.55;                         // wet lower rim
    else if(ly>open+.075&&ly<open+.100)l*=.62;                   // lid fold
  }
  if(id==SKIN){
    float A=g_age;
    if(p.z>.3&&p.y>.42&&p.y<.86)l*=1.-.42*A*smoothstep(.35,.95,sin(p.y*42.+.8*sin(p.x*6.)))*smoothstep(.62,.3,q.x);
    float bag=abs(length(q.xy-vec2(.30*g_eyeSpace,.10))-.215);
    if(p.y<.02&&p.z>.4)l*=1.-.38*A*smoothstep(.035,.0,bag);
    if(p.z>.4)l*=1.-.45*A*smoothstep(.04,.0,ln(q.xy,vec2(.22,-.20),vec2(.36,-.46)));
    if(q.y<.0&&p.z>.7&&q.x<.55)str+=.2; // ruddy cheeks and nose
    float sc=1.;
    if(is(g_scar,1))sc=ln(p.xy,vec2(.18,.72),vec2(.42,-.28));
    if(is(g_scar,2))sc=min(ln(p.xy,vec2(-.62,-.02),vec2(-.20,-.26)),ln(p.xy,vec2(-.50,.08),vec2(-.40,-.24)));
    if(p.z>.25&&sc<.028){id=SCAR;}
    if(is(g_scar,3)){float a=atan(p.x+.12,p.y-.35),r=abs(length(vec2(p.x+.12,p.y-.35))-.50);
      if(p.z>-.1&&a>-1.4&&a<1.2&&(r<.018||(r<.07&&fract(a*7.)<.28))){id=SCAR;l*=.5;}}
    if(is(g_scar,4)&&p.z>.2&&length((p.xy-vec2(-.48,-.14))*vec2(1.,1.3))<.17+.05*noise(p*9.)){id=SCAR;l*=.8+.35*noise(p*22.);} // a burn
    bool pt=false;
    if(is(g_paint,1))pt=abs(p.y-.10)<.13&&p.z>.1;
    if(is(g_paint,2))pt=p.z>.3&&(abs(q.x-.42)<.035||abs(q.x-.54)<.03)&&p.y<.02||p.z>.6&&abs(p.x)<.05&&p.y<-.58;
    if(is(g_paint,3))pt=p.z>.3&&p.y>.42&&(abs(q.x-(p.y-.42)*.9)<.04||abs(q.x-.40+(p.y-.42)*.5)<.03);
    if(is(g_paint,4))pt=p.x>0.&&p.z>-.3&&p.y>-.35;
    if(pt&&id==SKIN)id=PAINT;
    if(is(g_paint,5)&&id==SKIN&&p.z>.25){float n=noise(p*3.6+2.)*.7+noise(p*9.)*.3;if(n>.58&&(q.y<.12&&q.x>.22||p.y>.48))id=SOOT;} // forge soot
    if(is(g_paint,6)&&id==SKIN&&p.z>.5){vec2 rp=p.xy-vec2(0,.62);                                          // a glowing rune
      float rn=min(ln(rp,vec2(0,-.15),vec2(0,.15)),min(ln(rp,vec2(0,-.01),vec2(.11,.13)),ln(rp,vec2(0,-.01),vec2(-.11,.13))));
      if(rn<.028)id=RUNE;}
    if(is(g_paint,7)&&id==SKIN&&p.z>.45&&q.y<.14&&q.y>-.36&&q.x<.62&&dots(p,14.,.45,.30)>.5)l*=.70;       // freckles
  }
  return p.z>.35&&length(e*vec3(1.,1.12,.8))<er*1.62&&(id==SKIN||id==PAINT||id==SCAR||id==SOOT||id==EYE||id==IRIS||id==PUPIL||id==GLINT||id==LASH);
}
";
}
