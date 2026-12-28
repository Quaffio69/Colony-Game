namespace ColonyGame.UI;

internal static partial class FaceShaders
{
    /// <summary>
    /// The look shader (the handoff's, as compute): one character per cell; density carries the shading, ink colour the
    /// material's. Cells round the eyes split into eyeX by eyeX native-size characters that read the finer eye pass. Ours
    /// on top: the materials the other looks add (gills, glows, pale cloth, soot, runes) and, for the animals, a material
    /// whose colour is read per sample from a fourth image (uD) instead of the face's six.
    /// </summary>
    public const string LookCode = @"#version 450
layout(local_size_x=8,local_size_y=8,local_size_z=1) in;
layout(set=0,binding=0,rgba8) uniform restrict readonly image2D uA;
layout(set=0,binding=1,rgba8) uniform restrict readonly image2D uB;
layout(set=0,binding=2,rgba8) uniform restrict readonly image2D uC;
layout(set=0,binding=3,rgba8) uniform restrict readonly image2D uEA;
layout(set=0,binding=4,rgba8) uniform restrict readonly image2D uEB;
layout(set=0,binding=5,rgba8) uniform restrict readonly image2D uEC;
layout(set=0,binding=6,rgba8) uniform restrict readonly image2D uD;   // per-sample colour (animals), else 1x1
layout(set=0,binding=7,rgba8) uniform restrict writeonly image2D OUT;
layout(set=0,binding=8,std430) restrict readonly buffer Params { float S[]; };
layout(set=0,binding=9,std430) restrict readonly buffer Font { uint FONT[]; }; // the 1024x16 atlas, a texel each
#define p_cols S[0]
#define p_font S[1]
#define p_wrap S[2]
#define p_polar S[3]
#define p_mapBy S[4]
#define p_fill S[5]
#define p_line S[6]
#define p_eyeX S[7]
#define p_eyePop S[8]
#define p_dither S[9]
#define p_dAmt S[10]
#define p_dScale S[11]
#define p_levels S[12]
#define p_contrast S[13]
#define p_bright S[14]
#define p_color S[15]
#define p_pal S[16]
#define p_yaw2 S[17]
#define p_yaw3 S[18]
#define p_pitch S[19]
#define p_zoom S[20]
#define uCol(i) vec3(S[24+(i)*3],S[25+(i)*3],S[26+(i)*3])
#define uPal(i) vec3(S[42+(i)*3],S[43+(i)*3],S[44+(i)*3])
#define uBg vec3(S[57],S[58],S[59])
#define uRes vec2(S[60],S[61])
#define uEOff vec2(S[62],S[63])
#define uOutH S[64]
#define uClear S[65]
#define uOut ivec2(int(S[66]+.5),int(S[67]+.5))
#define uEBox ivec2(int(S[68]+.5),int(S[69]+.5))
#define uRamp(i) int(S[70+(i)]+.5)

float sat(float x){return clamp(x,0.,1.);}
float lum(vec3 c){return dot(c,vec3(.3,.59,.11));}
ivec2 lim(ivec2 p,int k){return k>1?clamp(p-ivec2(uEOff),ivec2(0),uEBox-1):clamp(p,ivec2(0),ivec2(uRes)-1);}
vec4 B(ivec2 p,int k){return k>1?imageLoad(uEB,lim(p,k)):imageLoad(uB,lim(p,1));}
float mid(ivec2 p,int k){return floor((k>1?imageLoad(uEA,lim(p,k)).w:imageLoad(uA,lim(p,1)).w)*255.+.5);}
float bay(ivec2 p,int n){float r=0.,w=.25;for(int i=0;i<n;i++){int x=(p.x>>i)&1,y=(p.y>>i)&1;r+=float(((x^y)<<1)|y)*w;w*=.25;}return r+.5/float(1<<(2*n));}
float thr(ivec2 px,float fa){
  int s=int(p_dScale+.5);ivec2 p=px/s;vec2 f=vec2(p);int k=int(p_dither+.5);
  if(k==0)return bay(p,1);
  if(k==1)return bay(p,2);
  if(k==2)return bay(p,3);
  if(k==3)return fract(52.9829189*fract(dot(f,vec2(.06711056,.00583715))));
  if(k==4){vec2 r=mat2(.7071,.7071,-.7071,.7071)*f*1.57;return sat(.5+.25*(cos(r.x)+cos(r.y)));}
  if(k==5)return fract((f.x+f.y)*.25)*.75+.125;
  float q=floor(fa*4.+.5);vec2 n=q==1.?vec2(-.5,.5):q==2.?vec2(1,0):q==3.?vec2(.5,.5):vec2(0,1);
  return fract(dot(f,n)*.3334+.01)*.8+.1;
}
vec3 ALB=vec3(.5); // the colour of the cell's winning sample, for the per-sample materials
vec3 albedo(float id){
  vec3 s=uCol(0),h=uCol(1);
  if(id==1.)return s; if(id==2.||id==5.)return h; if(id==3.)return h*.88; if(id==4.)return min(h*1.14+.02,1.);
  if(id==6.)return vec3(.95,.93,.86); if(id==7.)return s*vec3(.86,.56,.54); if(id==8.)return uCol(2); if(id==9.)return uCol(3);
  if(id==10.)return mix(uCol(3),vec3(.62,.54,.44),.7); if(id==11.)return vec3(.42,.32,.24); if(id==12.)return uCol(5);
  if(id==13.)return vec3(.04); if(id==14.)return uCol(4); if(id==15.)return uCol(5); if(id==16.)return s*vec3(.80,.48,.46);
  if(id==17.)return vec3(1.);if(id==18.)return s*s*vec3(.20,.17,.20)+.02;
  if(id==19.)return h; if(id==20.)return min(h*1.2+.15,1.); if(id==21.)return mix(uCol(3),vec3(.92,.88,.78),.72);
  if(id==22.)return s*.36+.01; if(id==23.)return min(uCol(5)*1.3+.15,1.);
  if(id>=25.)return ALB;
  return vec3(0);
}
vec3 shade(vec3 a,float t){
  vec3 dk=a*a*.42+vec3(.035,.025,.075),li=mix(a,vec3(1.,.95,.82),.55);
  return t<.55?mix(dk,a,t/.55):mix(a,li,(t-.55)/.45);
}
vec3 tone(float id,float t){
  vec3 a=albedo(id);int m=int(p_color+.5);
  if(m==0)return shade(a,t);
  float x=sat(t);
  float i=x*4.;int k=int(floor(i));vec3 c=k>=4?uPal(4):mix(uPal(k),uPal(k+1),step(.5,fract(i)));
  if(m==2){bool ac=id==8.||id==12.||id==14.||id==15.||(id>=2.&&id<=5.)||id==19.||id==20.||id==23.;if(ac&&t>.05)c=mix(c,shade(a,t),.92);}
  return c;
}
float lit(float l,float id){
  if(int(p_color+.5)>0&&id>0.&&id<25.)l*=.62+.62*sqrt(lum(albedo(id)));
  l=(l-.45)*p_contrast+.45+p_bright;return sat(l);
}
float quant(float l,float th){float n=p_levels-1.;return sat(floor(l*n+.5+(th-.5)*p_dAmt*.98)/n);}
float ink(int glyph,ivec2 s){return float(FONT[((p_font>.5?0:8)+s.y)*1024+glyph*8+s.x]);}
void main(){
  ivec2 gid=ivec2(gl_GlobalInvocationID.xy);
  if(gid.x>=uOut.x||gid.y>=uOut.y)return;
  vec2 FC=vec2(float(gid.x),uOutH-1.-float(gid.y))+.5; // gl_FragCoord: y up
  ivec2 cs=p_font>.5?ivec2(6,8):ivec2(4,6);
  int X=int(p_eyeX+.5),k=1;
  ivec2 op=gid;                                                  // counts from the top
  ivec2 cell=op/(cs*X),s=op/X-cell*cs;bool wrap=p_wrap>.5;
  ivec2 g=ivec2(cell.x*2,int(uRes.y)-2-cell.y*2);
  if(wrap)g=ivec2(FC)/X;
  float z=0.;for(int i=0;i<4;i++)z+=imageLoad(uC,lim(wrap?g:g+ivec2(i&1,i>>1),1)).x;
  bool eyes=z>1.5;
  if(wrap){
    if(eyes&&X>1&&mid(ivec2(FC),X)>0.){k=X;g=ivec2(FC);}
    vec4 w=k>1?imageLoad(uEC,lim(g,k)):imageLoad(uC,lim(g,1));
    int a=int(w.y*255.+.5),b=int(w.z*255.+.5);s=ivec2(a&7,a>>3);cell=ivec2(b&15,b>>4);
  }else if(eyes&&X>1){k=X;cell=op/cs;s=op-cell*cs;g=ivec2(cell.x*2,int(uRes.y)*k-2-cell.y*2);}
  float id=0.,best=-1.,n=0.,l=0.,raw=0.,fa=0.,dmin=1.;float ids[4];
  for(int i=0;i<4;i++){ivec2 q=wrap?g:g+ivec2(i&1,i>>1);ids[i]=mid(q,k);
    if(ids[i]>0.){vec4 b=B(q,k);n+=1.;raw+=b.x;l+=lit(b.x,ids[i]);dmin=min(dmin,b.z);}}
  if(n<2.){imageStore(OUT,gid,vec4(uClear>.5?vec3(0):uBg,1.-uClear));return;}
  l/=n;raw/=n;
  for(int i=0;i<4;i++){if(ids[i]==0.)continue;float w=0.;for(int j=0;j<4;j++)w+=float(ids[j]==ids[i]);
    w+=ids[i]==17.?2.6:ids[i]==13.?1.2:ids[i]==14.?.8:ids[i]==6.?.5:0.;
    if(w>best){best=w;id=ids[i];ivec2 q=wrap?g:g+ivec2(i&1,i>>1);fa=B(q,k).w;if(id>=25.)ALB=imageLoad(uD,clamp(q,ivec2(0),imageSize(uD)-1)).rgb;}}
  bool ball=id==6.||id==13.||id==14.||id==17.||id==18.;
  bool dark=p_polar>.5;int m=int(p_color+.5);
  float th=thr(cell,fa);
  vec3 fg,bg;int d;int row=0;
  if(ball){
    // ---- eyes: own contrast, own character set ----
    l=sat((raw-.5)*p_eyePop+.5);
    if(id==17.)l=1.;if(id==13.)l=0.;
    row=4;float t=sat(floor(l*5.+th)/5.);
    d=int(clamp(floor((dark?1.-l:l)*9.+th),0.,9.));
    if(m==1){
      if(id==6.){bg=uPal(3);fg=dark?uPal(1):uPal(4);if(dark)bg=uPal(4);}
      else if(id==14.){bg=l>.40?uPal(2):uPal(1);fg=dark?uPal(0):uPal(3);}
      else{bg=uPal(0);fg=uPal(1);}
      if(id==17.)bg=fg=uPal(4);
    }else{
      vec3 a=albedo(id);
      if(id==6.){fg=dark?a*.50:a*mix(.60,1.05,t);bg=dark?a*mix(.62,1.,t):a*mix(.20,.72,t);}
      else if(id==14.){fg=dark?a*.35:min(mix(a,vec3(1),.35)*mix(.45,1.25,t),1.);bg=a*mix(.22,.95,t);}
      else if(id==18.){fg=a*1.5;bg=a*.55;}
      else{fg=vec3(.10,.08,.12);bg=vec3(.03,.02,.04);}
      if(id==17.)fg=bg=vec3(1);
    }
    if(!dark&&id==6.)bg=mix(uBg,bg,max(p_fill,.75));
  }else{
    float dn=1.,e=1.;
    ivec2 nb[4];nb[0]=ivec2(-1,0);nb[1]=ivec2(2,0);nb[2]=ivec2(0,-1);nb[3]=ivec2(0,2);
    if(wrap){e=imageLoad(uA,lim(g,1)).z<.64&&k==1?0.:1.;dn=dmin;}
    else if(k==1)for(int i=0;i<4;i++){dn=min(dn,B(g+nb[i],1).z);e=min(e,mid(g+nb[i],1));}
    if(p_line>.02&&dmin-dn>.12-.08*p_line)l*=1.-.75*p_line;       // crease where a nearer shape overlaps
    float t=quant(l,th),st=1./(p_levels-1.);
    d=int(clamp(floor((dark?1.-l:l)*9.+.5+(th-.5)*p_dAmt),0.,9.));
    if(p_line>.02&&(n<3.5||e==0.))d=max(d,dark?int(3.+5.*p_line):2); // keep the silhouette readable
    if(!dark)d=max(d,1);
    if(p_mapBy>.5)row=id>=2.&&id<=5.||id==19.||id==26.?1:id==8.||id==12.||id==20.||id==23.||id==27.||id==29.?2:id==9.||id==10.||id==11.||id==21.||id==28.?3:0;
    float ti=dark?min(t,1.-st)*.8:max(t,st),tb=dark?min(1.,t+.30):t*.5;
    if(m==1){ti=dark?min(t,.45):max(t,.55);tb=dark?max(t,.75):min(t,.45);}
    fg=tone(id,ti);bg=mix(uBg,tone(id,tb),p_fill);
    if(!dark&&p_fill<.5&&m!=1)fg=mix(fg,vec3(.78,.80,.76),sat(.34-lum(fg))*1.5); // black beards stay visible
  }
  float a=ink(uRamp(row*10+d),s);
  imageStore(OUT,gid,vec4(mix(bg,fg,a),1));
}
";
}
