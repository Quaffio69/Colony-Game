namespace ColonyGame.UI;

/// <summary>
/// The other looks' heads, made like the handoff's dwarf (the same helpers, light and materials): their slots are
/// <see cref="Colony.Core.Agents.FaceLooks"/>'s. Each has a <c>map</c> (the shapes, as distances) and a <c>paint</c>
/// (what is drawn on: eyes, markings) that also says where the eye zone is.
/// </summary>
internal static partial class FaceShaders
{
    // ---- Aliens: a great vault of a skull over a small chin, huge glossy eyes, antennae with glowing bulbs ------------

    private const string Aliens = @"
#define a_soft G[0]
#define a_headW G[1]
#define a_headH G[2]
#define a_jaw G[3]
#define a_chin G[4]
#define a_dome G[5]
#define a_type G[6]
#define a_cheek G[7]
#define a_eyeSize G[8]
#define a_eyeSpace G[9]
#define a_eyeTilt G[10]
#define a_eyes G[11]
#define a_lid G[12]
#define a_nose G[13]
#define a_mouth G[14]
#define a_smile G[15]
#define a_extra G[16]
#define a_antLen G[17]
#define a_antCurl G[18]
#define a_gem G[19]
#define a_hair G[20]
#define a_hairLen G[21]
#define a_ears G[22]
#define a_earSize G[23]
#define a_mark G[24]
#define a_collar G[25]
#define a_ridge G[26]
#define a_age G[27]
#define SHEEN .34

vec3 vaultC(){return vec3(0,.46+(is(a_type,1)?.14:is(a_type,2)?.06:0.),-.12);}
vec3 vaultR(){vec3 r=vec3(.86*a_headW,.78*a_headH,.90)*a_dome;if(is(a_type,1))r.y*=1.2;if(is(a_type,2))r*=vec3(1.12,1.05,1.06);return r;}
float vault(vec3 q,float grow){
  vec3 c=vaultC(),r=vaultR();
  float s=ell(q-c,r+grow);
  if(is(a_type,3)){s=sm(s,ell(q-vec3(.34*a_headW,c.y+.16,-.14),vec3(.56,.62,.82)*a_dome+grow),.2);s=sx(s,-(length(vec2(q.x,q.y-(c.y+r.y+.10)))-.22),.16);}
  if(is(a_type,4))s=sm(s,ell(q-vec3(.50*a_headW,c.y+.04,-.34),vec3(.46,.54,.60)*a_dome+grow),.12);
  return s;
}
// the eye's own frame: tilted (the outer corner up) and its radii by kind
vec3 eyeR(){
  vec3 r=is(a_eyes,1)?vec3(.36,.19,.19):is(a_eyes,2)?vec3(.15,.15,.14):is(a_eyes,3)?vec3(.25,.055,.12):is(a_eyes,4)?vec3(.12,.09,.10):is(a_eyes,5)?vec3(.21,.10,.14):vec3(.30,.145,.16);
  return r*a_eyeSize;
}
vec3 eyeC(){return vec3(.33*a_eyeSpace,.06,.66);}
vec3 eyeLocal(vec3 q){
  vec3 e=q-eyeC();float t=is(a_eyes,2)||is(a_eyes,4)?0.:.22+.30*a_eyeTilt,ct=cos(t),st=sin(t);
  e.xy=mat2(ct,-st,st,ct)*e.xy;return e;
}
float map(vec3 p){
  float side=p.x<0.?-1.:1.;
  vec3 q=vec3(abs(p.x),p.yz);
  float W=a_headW,F=a_soft;
  ID=0.;DIR=vec3(0,-1,0);
  float d=1e5;
  vec3 vc=vaultC(),vr=vaultR();
  float s=vault(q,0.);
  // the face: narrowing to a small chin
  s=sm(s,ell(q-vec3(0,-.20,.24),vec3(.52*a_jaw,.60,.60)),.40);
  s=sm(s,length(q-vec3(0,-.72-.14*a_chin,.44))-.09,.32);
  s=sm(s,length(q-vec3(.38*W,-.12,.42))-(.12+.08*a_cheek),.2);
  if(a_ridge>.35)s=sm(s,seg(q,vec3(.06,.36,.80),vec3(.52,.40,.58),.03+.07*a_ridge,.03),.12);
  // eyes in shallow sockets
  vec3 eR=eyeR(),el=eyeLocal(q);
  s=sx(s,-ell(el,eR*1.16+.02),.05);
  float lid=max(ell(el,eR*1.08+.012),-(el.y-eR.y*(1.-1.2*a_lid)));
  if(a_lid>.08)s=sm(s,lid,.02);
  vec3 e3=p-vec3(0,.42,.80);
  if(is(a_eyes,5))s=sx(s,-(length(e3)-.13),.04);
  // nose and mouth
  if(is(a_nose,1))s=sm(s,ell(q-vec3(0,-.16,.80),vec3(.07,.10,.08)),.06);
  if(!is(a_nose,2))s=sx(s,-seg(q,vec3(.045,-.19,.86),vec3(.06,-.25,.83),.016,.012),.02);
  float mw=is(a_mouth,1)?.07:.15;
  if(!is(a_mouth,3))s=sx(s,-seg(q,vec3(0,-.46,.80),vec3(mw,-.46+a_smile*(is(a_mouth,2)?.07:.03),.76),.014,.008),.02);
  // ears: holes or fins
  vec3 ep=q-vec3(.80*W*a_dome,.08,-.12);
  if(is(a_ears,1))s=sx(s,-(length(ep)-.045*a_earSize),.03);
  if(is(a_ears,2)){vec3 f=ep;f.xz=mat2(.80,.60,-.60,.80)*f.xz;s=sm(s,ell(f-vec3(.04,.04,-.06),vec3(.035,.24,.20)*a_earSize)+.01*sin(f.y*40.),.05);}
  // neck
  s=sm(s,seg(p,vec3(0,-.6,-.06),vec3(0,-1.6,-.15),.24-.04*F,.30-.05*F),.15);
  // crest ridge, bumps, frill
  if(is(a_extra,3))s=sm(s,max(ell(q-vec3(0,vc.y+.04,-.20),vec3(.055,vr.y+.13,vr.z+.06)),-q.y+.25)+.012*sin(p.z*30.),.06);
  if(is(a_extra,4)){float b=min(min(length(p-vec3(0,vc.y+vr.y-.02,.05)),length(q-vec3(.30*W,vc.y+vr.y-.10,-.08))),length(q-vec3(.22*W,vc.y+vr.y-.20,-.50)));s=sm(s,b-.10,.08);}
  U(d,s,SKIN,vec3(0,-1,0));
  U(d,ell(el,eR),EYE,vec3(1,0,0));
  if(is(a_eyes,5))U(d,length(e3)-.105,EYE,vec3(1,0,0));
  if(is(a_hair,2)){float f=max(abs(p.x)-.022,ell(q-vec3(0,vc.y+.06,-.24),vec3(.5,vr.y+.20,vr.z+.12))+.035*sin(atan(p.y-vc.y,p.z+.2)*14.));
    f=max(f,-vault(q,.02));U(d,f,GILL,vec3(0,0,-1));}
  // antennae with glowing bulbs
  if(is(a_extra,1)||is(a_extra,2)){
    vec3 b0=is(a_extra,1)?vec3(.30*W,vc.y+vr.y*.84,-.16):vec3(0,vc.y+vr.y*.98,-.10);
    vec3 pp=is(a_extra,1)?q:p;
    vec3 b1=b0+vec3(is(a_extra,1)?.16+.10*a_antCurl:.10*a_antCurl,.36*a_antLen,-.04);
    vec3 b2=b1+vec3(is(a_extra,1)?.10+.16*a_antCurl:.18*a_antCurl,.30*a_antLen,.10);
    float a=sm(seg(pp,b0,b1,.042,.03),seg(pp,b1,b2,.03,.022),.04);
    U(d,a,SKIN,vec3(0,1,0));
    U(d,length(pp-b2)-.085,GLOW,vec3(1,0,0));
  }
  // trailing filaments down the back
  if(is(a_hair,1)){
    float f=1e5;
    for(int i=uZero;i<3;i++){float k=float(i);vec3 a=vec3(.12+.20*k,vc.y+.20-.08*k,-.72+.06*k),b=vec3(.28+.24*k,-.45-.45*a_hairLen+.1*k,-.72+.08*k);
      f=min(f,seg(q,a,b,.035,.02)+.01*sin(p.y*20.+k));}
    U(d,f,HAIR,vec3(0,-1,0));
  }
  // a crest stone set in the brow
  if(a_gem>.5){vec3 g=p-vec3(0,.60,.76);U(d,ell(g,vec3(.075,.095,.05)),GLOW,vec3(1,0,0));U(d,torus(g.xyz-vec3(0,0,-.01),.09,.022),METAL,vec3(1,0,0));}
  // the suit
  float bod=ell(p-vec3(0,-1.98,-.18),vec3(1.32-.15*F,.70,.62));
  U(d,bod,CLOTH,vec3(1,-.5,0));
  vec3 cp=p-vec3(0,-1.25,-.12);
  float R=length(cp.xz*vec2(.95,1.));
  if(is(a_collar,0))U(d,max(abs(R-.34)-.035,abs(cp.y-.05)-.20)-.01,METAL,vec3(1,0,0));
  if(is(a_collar,1)){float r=1e5;for(int i=uZero;i<3;i++)r=min(r,length(vec2(R-.33-.03*float(i),cp.y-.16+.13*float(i)))-.045);U(d,r,METAL,vec3(1,0,0));}
  if(is(a_collar,2))U(d,(length(vec2(R-.58,cp.y*.85+.04*sin(atan(cp.x,cp.z)*2.)))-.20)*.9,CLOTH,vec3(1,.1,0));
  return d;
}

bool paint(vec3 p,vec3 N,inout float id,inout float l,inout float str){
  vec3 q=vec3(abs(p.x),p.yz);
  vec3 eR=eyeR(),el=eyeLocal(q);vec3 n=el/eR;
  if(id==EYE){
    vec3 w=p-vec3(sign(p.x)*.33*a_eyeSpace,.06,.66);           // in the world, so both glints sit the same way
    bool third=length(p-vec3(0,.42,.80))<.13;
    if(third){w=p-vec3(0,.42,.80);n=w/.105;}
    id=IRIS;
    l=.26+.50*smoothstep(.9,-.8,n.y)+.18*smoothstep(.5,1.,length(n.xy));
    float k=third?.105:min(eR.x,eR.y*1.6);
    if(length(w.xy-vec2(-.42,.34)*k)<.15*k||length(w.xy-vec2(.30,-.36)*k)<.06*k)id=GLINT;
    else if(abs(n.x)<.14&&abs(n.y)<.75&&!is(a_eyes,3))id=PUPIL;
    str=.5;
  }
  if(id==SKIN&&p.z>.3){
    float lid=length(n*vec3(1.,1.,1.))-1.;
    if(lid>0.&&lid<.16&&n.y>0.)l*=.62;                         // the lid's line over the eye
  }
  if(id==SKIN){
    if(is(a_mark,1)&&dots(p,6.,.55,.32)>.5&&p.y>-.5)id=PAINT;
    if(is(a_mark,2)&&p.z>.3&&abs(fract((q.x+p.y*.4)*7.)-.5)<.16&&q.x>.30&&p.y<.2&&p.y>-.5)id=PAINT;
    if(is(a_mark,3)&&p.z>.3&&q.y<.15&&dots(p,14.,.4,.28)>.5)l=min(1.,l*1.35+.08);
    if(is(a_mark,4)&&noise(p*3.2)>.6)id=PAINT;
    if(is(a_mark,5)&&p.y>.55&&abs(noise(p*vec3(5.,9.,5.))-.5)<.04)l*=.62;
    if(a_age>.6&&p.z>.5&&p.y>-.6&&p.y<-.3)l*=1.-.4*(a_age-.6)*smoothstep(.04,0.,ln(q.xy,vec2(.18,-.30),vec2(.30,-.52)));
  }
  if(id==CLOTH&&p.z>0.&&p.y<-1.3){                            // glowing piping and panel seams on the suit
    if(abs(abs(p.x)-.42-.1*(p.y+1.3))<.025)id=GLOW;
    else if(abs(p.x)<.012)l*=.6;
  }
  return p.z>.3&&length(n*vec3(1.,1.2,.9))<1.7&&(id==SKIN||id==PAINT||id==EYE||id==IRIS||id==PUPIL||id==GLINT||id==LASH);
}
";

    // ---- Kaijin: a broad flat head, beady eyes set wide, the wide smile, three feathery gills a side ------------------

    private const string Kaijin = @"
#define k_soft G[0]
#define k_headW G[1]
#define k_headH G[2]
#define k_snout G[3]
#define k_type G[4]
#define k_cheek G[5]
#define k_age G[6]
#define k_eyeSize G[7]
#define k_eyeSpace G[8]
#define k_eyes G[9]
#define k_lid G[10]
#define k_mouthW G[11]
#define k_smile G[12]
#define k_mouth G[13]
#define k_gills G[14]
#define k_gillLen G[15]
#define k_fluff G[16]
#define k_bitten G[17]
#define k_wear G[18]
#define k_mark G[19]
#define k_robe G[20]
#define k_ring G[21]
#define SHEEN .45

vec3 hR(){vec3 r=vec3(.98*k_headW,.66*k_headH,.85);if(is(k_type,1))r=vec3(.90*k_headW,.76*k_headH,.85);if(is(k_type,2))r*=vec3(1.06,.84,1.);return r;}
float headK(vec3 q,float grow){
  float S=k_snout*(is(k_type,3)?1.25:1.);
  float s=ell(q-vec3(0,.18,0),hR()+grow);
  return sm(s,ell(q-vec3(0,-.02,.28),vec3(.80*k_headW,.50*k_headH,.62*S)+grow),.30);
}
vec3 eyeK(){float S=k_snout*(is(k_type,3)?1.25:1.);return vec3(.50*k_eyeSpace,.26,max(.72,.28+.34*S)+.01);} // (sat on the surface, however long the snout)
float eyeRK(){return .12*k_eyeSize*(is(k_eyes,1)?1.3:is(k_eyes,3)?1.12:1.);}
// one frond: a stalk with feathers along it
float frond(vec3 q,vec3 a,vec3 b,float fl,inout vec3 dir){
  vec3 pa=q-a,ba=b-a;float L=length(ba),h=sat(dot(pa,ba)/(L*L));vec3 c=pa-ba*h;
  float f=.05+fl*.13*sqrt(max(sin(h*3.14159),0.))*(.55+.45*sin(h*L*40.));
  dir=ba;
  return (length(c)-mix(f,.02,h*h))*.62;
}
float map(vec3 p){
  float side=p.x<0.?-1.:1.;
  vec3 q=vec3(abs(p.x),p.yz);
  float W=k_headW,F=k_soft;
  ID=0.;DIR=vec3(0,-1,0);
  float d=1e5;
  float s=headK(q,0.);
  s=sm(s,length(q-vec3(.52*W,-.10,.36))-(.16+.08*k_cheek),.2);
  s=sx(s,-(q.y+.50-.1*q.z),.25);                                    // a soft flat underside to the jaw
  vec3 ec=eyeK();float er=eyeRK();
  s=sm(s,length(q-ec+vec3(0,0,.09))-er*1.3,.10);                // the mounds the eyes sit in
  // the wide smile
  float mw=.62*k_mouthW*W*(is(k_mouth,2)?.55:1.),sy=.08+.10*k_smile*(is(k_mouth,4)?0.:1.)+(is(k_mouth,1)?.05:0.);
  vec3 m0=vec3(0,-.14,.88),m1=vec3(mw*.55,-.12+sy*.35,.80),m2=vec3(mw,-.10+sy,.60);
  float mo=min(seg(q,m0,m1,.024,.022),seg(q,m1,m2,.022,.016));
  if(is(k_mouth,3))mo=min(mo,ell(q-vec3(0,-.14,.82),vec3(.18,.06,.10)));
  s=sx(s,-mo,.03);
  s=sx(s,-(length(q-vec3(.12,.10,.90))-.022),.02);              // nostrils
  // neck and lids
  s=sm(s,seg(p,vec3(0,-.4,-.12),vec3(0,-1.6,-.2),.42-.06*F,.54-.08*F),.18);
  vec3 e=q-ec;
  float open=er*(1.-1.1*k_lid-(is(k_eyes,2)?.7:0.));
  if(open<er*.95)s=sm(s,max(length(e)-er-.02,-(e.y-open)),.02);
  U(d,s,SKIN,vec3(0,-1,0));
  U(d,length(e)-er,EYE,vec3(1,0,0));
  // three gills a side
  float L=.72*k_gillLen*(is(k_gills,1)?.55:1.);
  vec3 gd;
  float gl=1e5;vec3 gdir=vec3(0,1,0);
  for(int i=uZero;i<3;i++){
    float k=float(i);
    vec3 a=vec3(.78*W,.42-.20*k,-.25);
    vec3 v=vec3(.55,.80-.62*k,-.40);
    if(is(k_gills,2))v=vec3(.70,1.05-.95*k,-.25);
    if(is(k_gills,3))v=vec3(.40,.55-.45*k,-.85);
    if(is(k_gills,5))v=vec3(.55,.10-.55*k,-.45);
    float len=L*(1.-.12*k)*(k_bitten>.5&&side<0.&&i==2?.45:1.);
    vec3 b=a+normalize(v)*len;
    float f=frond(q,a,b,k_fluff*(is(k_gills,6)?1.5:1.),gd);
    if(is(k_gills,4)){vec3 c2=b+vec3(-.10,.12,-.12)*len;f=min(f,frond(q,b,c2,k_fluff*.7,gd));}
    if(f<gl){gl=f;gdir=gd*vec3(side,1,1);}
    if(is(k_wear,2))U(d,torus((q-a-normalize(v)*.10).xzy,.06,.022),METAL,vec3(1,0,0));
  }
  U(d,gl,GILL,normalize(gdir));
  // what it wears: a pearl on the brow, jade studs, coral beads
  if(is(k_wear,1))U(d,length(p-vec3(0,.58,.62))-.075,EYE,vec3(1,0,0));
  if(is(k_wear,3)){float j=1e5;for(int i=uZero;i<3;i++)j=min(j,length(q-vec3(.12+.22*float(i),.66-.05*float(i)*float(i),.52-.12*float(i)))-.045);U(d,j,METAL,vec3(1,0,0));}
  // the robe
  float bod=ell(p-vec3(0,-1.98,-.18),vec3(1.50-.2*F,.72,.66));
  U(d,bod+sin(p.x*7.+p.y*4.)*.01,CLOTH,vec3(1,-.5,0));
  vec3 cp=p-vec3(0,-1.25,-.14);
  float R=length(cp.xz*vec2(.92,1.));
  if(is(k_robe,0)){
    U(d,max(max(length(vec2(R-.62,cp.y*.8))-.20,-cp.y-.35),-p.z-.2)+.0,PALE,vec3(1,.1,0));}
  if(is(k_robe,1))U(d,max(abs(R-.66)-.06,abs(cp.y-.05)-.22)-.01,CLOTH,vec3(1,0,0));
  if(is(k_robe,2)){float a=atan(cp.x,cp.z);U(d,(length(vec2(R-.82,cp.y*.9+.06*sin(a*7.)))-.20)*.9,CLOTH,vec3(1,.1,0));}
  if(is(k_wear,4)){float a=atan(cp.x,cp.z),st=6.2832/22.,ab=(floor(a/st)+.5)*st;
    U(d,length(cp-vec3(sin(ab)*.60,.16,cos(ab)*.60))-.06,METAL,vec3(1,0,0));}
  return d;
}

bool paint(vec3 p,vec3 N,inout float id,inout float l,inout float str){
  vec3 q=vec3(abs(p.x),p.yz);
  vec3 ec=eyeK();float er=eyeRK();
  vec3 w=p-vec3(sign(p.x)*ec.x,ec.y,ec.z);
  if(id==EYE&&length(w)<er+.01){
    vec3 n=w/er;
    id=PUPIL;l=.1;
    float ring=length(n.xy-vec2(sign(p.x)*.25,0.));
    if(k_ring>.5&&ring>.62&&ring<1.)id=IRIS;
    if(length(n.xy-vec2(-.35,.38))<.30)id=GLINT;
    str=.5;
  }else if(id==EYE)str=.5;                                       // the pearl
  if(id==SKIN){
    float mw=.62*k_mouthW*k_headW*(is(k_mouth,2)?.55:1.),sy=.08+.10*k_smile*(is(k_mouth,4)?0.:1.)+(is(k_mouth,1)?.05:0.);
    vec3 m1=vec3(mw*.55,-.12+sy*.35,.80);
    if(p.z>.35&&min(ln(q.xy,vec2(0,-.14),m1.xy),ln(q.xy,m1.xy,vec2(mw,-.10+sy)))<.032)id=SOOT;   // the smile
    float A=k_age;
    if(p.z>.4&&A>.5)l*=1.-.3*(A-.5)*smoothstep(.04,0.,abs(length(q.xy-vec2(.56*k_eyeSpace,.30))-.18));
    if(is(k_mark,1)&&dots(p,16.,.45,.25)>.5)id=PAINT;
    if(is(k_mark,2)&&dots(p,6.,.5,.30)>.5)id=PAINT;
    if(is(k_mark,3)&&noise(p*2.6+4.)>.58)id=PAINT;
    if(is(k_mark,4)&&p.y<-.08&&p.z>.25)id=PAINT;
    if(is(k_mark,5)&&dots(p,12.,.18,.25)>.5)id=PAINT;
  }
  return p.z>.2&&length(w)<er*2.6&&(id==SKIN||id==PAINT||id==EYE||id==IRIS||id==PUPIL||id==GLINT);
}
";

    // ---- Homunculi: vat-quickened clay, big lumpy heads, ember eyes deep in their sockets -----------------------------

    private const string Homunculi = @"
#define h_headW G[0]
#define h_headH G[1]
#define h_lump G[2]
#define h_brow G[3]
#define h_noseLen G[4]
#define h_nose G[5]
#define h_mouth G[6]
#define h_eyeSize G[7]
#define h_eyeSpace G[8]
#define h_ears G[9]
#define h_cracks G[10]
#define h_prints G[11]
#define h_tuft G[12]
#define h_rune G[13]
#define h_drape G[14]
#define h_jaw G[15]
#define h_eyeTilt G[16]
#define SHEEN .10

vec3 eyeH(){return vec3(.30*h_eyeSpace,.14+.02*h_eyeTilt,.72);}
float map(vec3 p){
  vec3 q=vec3(abs(p.x),p.yz);
  float W=h_headW,H=h_headH;
  ID=0.;DIR=vec3(0,-1,0);
  float d=1e5;
  float s=ell(q-vec3(0,.25,-.05),vec3(.92*W,.88*H,.86));
  s=sm(s,ell(q-vec3(0,-.30,.12),vec3(.62*h_jaw,.45,.62)),.25);
  s+=(h_lump*.06*(noise(p*3.1)-.5)+.012*sin(p.x*9.+p.y*7.))*.9;  // pressed by hand, unevenly
  s=sm(s,seg(q,vec3(.05,.34,.80),vec3(.48*W,.36,.58),.06+.07*h_brow,.05),.10);
  // the maker's thumbprints
  if(h_prints>.3){s=sx(s,-(length(p-vec3(.42,.62,.62))-.16),.05*h_prints);s=sx(s,-(length(p-vec3(-.55,-.05,.60))-.14),.05*h_prints);}
  // nose
  if(is(h_nose,0))s=sm(s,length(p-vec3(0,-.02,.84+.08*h_noseLen))-.13,.08);
  if(is(h_nose,1))s=sm(s,ell(p-vec3(0,-.02,.84),vec3(.06,.10,.10+.05*h_noseLen)),.05);
  if(is(h_nose,2))s=sm(s,seg(p,vec3(0,.12,.80),vec3(0,-.10,.94+.22*h_noseLen),.05,.085),.06);
  // deep sockets
  vec3 ec=eyeH();float er=.17*h_eyeSize;
  s=sx(s,-(length(q-ec-vec3(0,0,.10))-er),.06);
  // the mouth
  vec3 m1=vec3(.26,-.40+(is(h_mouth,3)?.07:0.),.74);
  if(is(h_mouth,2))s=sx(s,-ell(q-vec3(0,-.42,.80),vec3(.16,.08,.14)),.04);
  else s=sx(s,-seg(q,vec3(0,-.44,.84),m1,.024,.016),.03);
  // ears
  vec3 ep=q-vec3(.88*W,.10,-.08);
  if(is(h_ears,1))s=sm(s,length(ep)-.12,.06);
  if(is(h_ears,2))s=sm(s,torus(ep.zyx-vec3(0,0,.04),.13,.045),.04);
  s=sm(s,seg(p,vec3(0,-.6,-.12),vec3(0,-1.6,-.2),.40,.48),.15);
  U(d,s,SKIN,vec3(0,-1,0));
  U(d,length(q-ec)-.12*h_eyeSize,GLOW,vec3(1,0,0)); // embers in the sockets
  // a sprout or a cap of moss
  if(is(h_tuft,1)){U(d,seg(p,vec3(.05,1.04*H,-.05),vec3(.10,1.32*H,0.),.022,.018),PAINT,vec3(0,1,0));
    vec3 lf=p-vec3(.20,1.36*H,0.);lf.xy=mat2(.8,.6,-.6,.8)*lf.xy;U(d,ell(lf,vec3(.14,.035,.07)),PAINT,vec3(1,0,0));
    vec3 lg=p-vec3(-.02,1.38*H,.02);lg.xy=mat2(.8,-.6,.6,.8)*lg.xy;U(d,ell(lg,vec3(.12,.03,.06)),PAINT,vec3(1,0,0));}
  if(is(h_tuft,2))U(d,max(ell(q-vec3(0,.30,-.08),vec3(.94*W,.92*H,.90)+.03)+.03*noise(p*12.),.62-p.y-.2*p.z),PAINT,vec3(0,1,0));
  // sackcloth over little shoulders
  float bod=ell(p-vec3(0,-1.92,-.18),vec3(1.20,.66,.62));
  U(d,bod+.012*sin(p.x*13.)*sin(p.y*11.),CLOTH,vec3(1,-.5,0));
  if(is(h_drape,1))U(d,max(bod-.03,abs(p.x-.35+(p.y+1.4)*.55)-.08),PALE,vec3(0,-1,0));
  return d;
}

bool paint(vec3 p,vec3 N,inout float id,inout float l,inout float str){
  vec3 q=vec3(abs(p.x),p.yz);
  vec3 ec=eyeH();
  if(id==SKIN){
    if(is(h_mouth,0)&&p.z>.6&&abs(p.y+.44+q.x*.15)<.07&&q.x<.26&&fract(q.x*14.)<.3)id=SOOT;            // stitches
    if(h_cracks>.3&&p.z>-.2){float c=abs(noise(p*vec3(4.,7.,4.)+1.)-.5);if(c<.022*h_cracks&&p.y>-.55)id=SOOT;}
    if(h_rune>.5&&p.z>.5){vec2 r=p.xy-vec2(0,.66);float rn=min(ln(r,vec2(-.10,-.08),vec2(.10,-.08)),min(ln(r,vec2(-.10,-.08),vec2(0,.12)),ln(r,vec2(.10,-.08),vec2(0,.12))));if(rn<.026)id=GLOW;}
    l*=.88+.24*noise(p*7.);                                      // clay, unevenly fired
  }
  return p.z>.3&&length((q-ec)*vec3(1.,1.15,.8))<.36&&(id==SKIN||id==SOOT||id==GLOW);
}
";

    // ---- Pips: a bright bean of a body, one big eye, an antenna whose bulb glows ------------------------------------

    private const string Pips = @"
#define p_width G[0]
#define p_height G[1]
#define p_lean G[2]
#define p_eyeSize G[3]
#define p_eyeY G[4]
#define p_lid G[5]
#define p_smile G[6]
#define p_mouth G[7]
#define p_antLen G[8]
#define p_antBend G[9]
#define p_bulb G[10]
#define p_spots G[11]
#define p_blush G[12]
#define p_sprout G[13]
#define SHEEN .40

vec3 eyeP(){return vec3(0,.22+.18*p_eyeY,.50);}
float eyeRP(){return .40*p_eyeSize;}
float bean(vec3 p,float grow){
  float W=p_width,H=p_height,Ln=p_lean;
  float a=length((p-vec3(.08*Ln,.25*H,0.))*vec3(1.,1.,1.12))-.80*W-grow;
  float b=length((p-vec3(-.06*Ln,-.80*H,.04))*vec3(1.,1.,1.08))-.95*W-grow;
  return sm(a,b,.65);
}
float map(vec3 p){
  vec3 q=vec3(abs(p.x),p.yz);
  float W=p_width,H=p_height;
  ID=0.;DIR=vec3(0,-1,0);
  float d=1e5;
  float s=bean(p,0.);
  vec3 ec=eyeP();float er=eyeRP();vec3 e=p-ec;
  s=sx(s,-(length(e)-er*1.06),.05);
  float open=er*(.95-.7*p_lid);
  s=sm(s,max(length(e)-er-.03,-(e.y-open)),.03);
  // the mouth
  float mw=is(p_mouth,1)?.30:.20;
  vec3 m0=vec3(0,ec.y-er-.20,.92),m1=vec3(mw,m0.y+.06+.08*p_smile,.86);
  if(is(p_mouth,2))s=sx(s,-(length(p-m0-vec3(0,-.02,-.02))-.08),.03);
  else s=sx(s,-seg(q,m0,m1,is(p_mouth,1)||is(p_mouth,3)?.05:.024,.018),.03);
  // little arms
  vec3 ar=q-vec3(.96*W,-.55*H,.10);ar.xy=mat2(.85,.52,-.52,.85)*ar.xy;
  s=sm(s,ell(ar,vec3(.16,.32,.17)),.08);
  U(d,s,SKIN,vec3(0,-1,0));
  U(d,length(e)-er,EYE,vec3(1,0,0));
  if(is(p_mouth,3))U(d,ell(p-m0-vec3(.02,-.04,-.02),vec3(.09,.05,.06)),LIP,vec3(1,0,0));
  // the antenna (two with the second one) and its glowing bulb
  for(int i=uZero;i<2;i++){
    if(i==1&&!is(p_sprout,2))break;
    float sd=i==0?1.:-1.;
    vec3 b0=vec3(.10*p_lean*sd,1.02*H,-.05),b1=b0+vec3(.16*p_antBend*sd,.40*p_antLen,.04),b2=b1+vec3(.24*p_antBend*sd,.36*p_antLen,-.04);
    U(d,sm(seg(p,b0,b1,.045,.032),seg(p,b1,b2,.032,.024),.04),SKIN,vec3(0,1,0));
    U(d,length(p-b2)-.13*p_bulb,GLOW,vec3(1,0,0));
  }
  if(is(p_sprout,1)){vec3 lf=p-vec3(-.25,1.10*H,0.);lf.xy=mat2(.8,-.6,.6,.8)*lf.xy;U(d,ell(lf,vec3(.20,.045,.10)),GILL,vec3(1,0,0));}
  return d;
}

bool paint(vec3 p,vec3 N,inout float id,inout float l,inout float str){
  vec3 q=vec3(abs(p.x),p.yz);
  vec3 ec=eyeP();float er=eyeRP();vec3 e=p-ec;
  if(id==EYE){
    float R=er*.58;vec2 c2=e.xy-vec2(0,-.05*er);float r=length(c2);
    l=.96-.30*smoothstep(.5,1.,length(e.xy)/er);
    if(e.z>0.){
      if(r<R){id=IRIS;float a=atan(c2.y,c2.x);l=.50+.30*smoothstep(.3,-1.,c2.y/R)+.16*sin(a*13.)*smoothstep(.35,.7,r/R);if(r>R*.82)l*=.42;if(r<R*.46)id=PUPIL;}
      if(length(e.xy-vec2(-.30,.28)*er)<.13*er||length(e.xy-vec2(.22,-.26)*er)<.05*er)id=GLINT;
    }
    float open=er*(.95-.7*p_lid);
    if(id!=GLINT)l*=mix(.45,1.,smoothstep(0.,open*.5,open-e.y));
    str=.5;
  }
  if(id==SKIN){
    if(p_blush>.35&&p.z>.4&&length(q.xy-vec2(.48*p_width,ec.y-er-.05))<.15)id=LIP;
    if(is(p_spots,1)&&dots(p,5.,.5,.30)>.5&&length(e)>er*1.25)id=PAINT;
    if(is(p_spots,2)&&p.z>.2&&length((p.xy-vec2(0,-.85*p_height))*vec2(1.,.8))<.55*p_width)id=PAINT;
    if(is(p_spots,3)&&abs(fract(p.y*3.2)-.5)<.12&&length(e)>er*1.2&&p.y<ec.y)l*=.7;
  }
  return length(e)<er*1.5&&(id==SKIN||id==EYE||id==IRIS||id==PUPIL||id==GLINT||id==LIP);
}
";

    // ---- Kani: little crabs, a shell, eyes on stalks, claws raised ------------------------------------------------

    private const string Kani = @"
#define c_shellW G[0]
#define c_shellH G[1]
#define c_spikes G[2]
#define c_stalk G[3]
#define c_eyeSize G[4]
#define c_claw G[5]
#define c_raise G[6]
#define c_fiddler G[7]
#define c_pattern G[8]
#define c_barnacles G[9]
#define c_fringe G[10]
#define c_bristles G[11]
#define SHEEN .50

vec3 eyeC(){return vec3(.34,.62+.25*c_stalk,.36);}
float shell(vec3 p){
  float W=c_shellW,H=c_shellH;
  float s=ell(p-vec3(0,-.12,-.05),vec3(1.22*W,.50*H,.95));
  float a=atan(p.x,p.z);
  s-=.05*c_spikes*max(0.,sin(a*9.))*smoothstep(.2,.9,p.z)*smoothstep(.0,-.4,abs(p.y+.12)-.2); // teeth round the front rim
  return s;
}
float map(vec3 p){
  float side=p.x<0.?-1.:1.;
  vec3 q=vec3(abs(p.x),p.yz);
  float W=c_shellW;
  ID=0.;DIR=vec3(0,-1,0);
  float d=1e5;
  float s=shell(p);
  s=sm(s,ell(p-vec3(0,-.48,.05),vec3(1.0*W,.34,.82)),.15);      // the body under it
  // eyes on stalks
  vec3 ec=eyeC();
  s=sm(s,seg(q,vec3(.26,.20,.62),ec-vec3(0,.06,-.02),.05,.04),.06);
  // the mouthparts, bristled
  s=sm(s,ell(q-vec3(.10,-.36,.84),vec3(.12,.16,.08))+.01*sin(p.y*40.)*c_bristles,.06);
  // legs
  for(int i=uZero;i<3;i++){float k=float(i);
    vec3 a=vec3(1.05*W,-.36,.25-.32*k),b=vec3(1.48*W,-.05-.04*k,.18-.38*k),c=vec3(1.62*W,-.85,.10-.42*k);
    s=min(s,sm(seg(q,a,b,.075,.06),seg(q,b,c,.06,.03),.04));}
  // claws raised before it (one great one in a fiddler)
  float big=1.+.5*c_fiddler*side;big=max(big,.6);
  vec3 sh=vec3(.80*W,-.30,.55),el=vec3(1.05*W,.05+.30*c_raise,.95),pc=vec3(.86,.45+.35*c_raise,1.20);
  float arm=sm(seg(q,sh,el,.08,.07),seg(q,el,pc,.07,.08*big),.05);
  vec3 cl=q-pc;cl.xy=mat2(.9,.44,-.44,.9)*cl.xy;
  float claw=ell(cl,vec3(.34,.24,.22)*c_claw*big);
  claw=sx(claw,-(ell(cl-vec3(-.22,.0,.06)*c_claw*big,vec3(.16,.05,.20)*c_claw*big)),.03);   // the gap between its fingers
  s=sm(s,min(arm,claw),.03);
  U(d,s,SKIN,vec3(0,-1,0));
  U(d,length(q-ec)-.10*c_eyeSize,EYE,vec3(1,0,0));
  if(c_barnacles>.5){float b=min(length(p-vec3(.45,.30,-.30)),length(p-vec3(-.30,.34,-.10)));U(d,max(b-.08,-(b-.04)),METAL,vec3(0,1,0));}
  return d;
}

bool paint(vec3 p,vec3 N,inout float id,inout float l,inout float str){
  vec3 q=vec3(abs(p.x),p.yz);
  vec3 ec=eyeC();
  vec3 w=p-vec3(sign(p.x)*ec.x,ec.y,ec.z);
  if(id==EYE){id=PUPIL;l=.1;if(length(w.xy-vec2(-.04,.045)*c_eyeSize)<.035*c_eyeSize)id=GLINT;str=.5;}
  if(id==SKIN){
    float big=max(1.+.5*c_fiddler*sign(p.x),.6);
    vec3 pc=vec3(.86,.45+.35*c_raise,1.20);
    if(length(q-pc-vec3(-.18,.02,.10)*c_claw*big)<.16*c_claw*big)id=PAINT;           // dark claw tips
    float top=p.y>-.2?1.:0.;
    if(top>.5&&is(c_pattern,1)&&dots(p,5.,.45,.30)>.5)id=PAINT;
    if(top>.5&&is(c_pattern,2)&&abs(fract(length(p.xz)*3.)-.5)<.1)l*=.68;
    if(top>.5&&is(c_pattern,3)&&noise(p*3.5)>.6)id=PAINT;
  }
  return length(w)<.26&&(id==SKIN||id==PAINT||id==EYE||id==PUPIL||id==GLINT);
}
";
}
