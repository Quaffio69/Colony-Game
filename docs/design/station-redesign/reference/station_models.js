// Reference generator for the station redesign (three.js r128). This is the code that produced every
// model in ../models/*.json. You do NOT need to port it: the JSON already holds every primitive, transform,
// material slot, sprite, emitter, light, spinner and active flag. Read it when you need to know exactly how a
// part was made, or to change a design and re-export. Open ../reference/viewer.html in a browser to see it run.


{
const PI=Math.PI,TAU=PI*2;
const V=(x,y,z)=>new THREE.Vector3(x,y,z);
const hash=n=>{const x=Math.sin(n*127.1+311.7)*43758.5453;return x-Math.floor(x);};
function rng(seed){let s=(Math.floor(seed*2654435761)>>>0)||1;return()=>{s^=s<<13;s>>>=0;s^=s>>>17;s^=s<<5;s>>>=0;return s/4294967296;};}
const SZ=[null,{w:2,d:1,u:1},{w:2,d:2,u:1},{w:3,d:2,u:2},{w:4,d:2,u:2},{w:4,d:3,u:3}];

/* ---------- palettes ---------- */
const SHARED={
 bark:{c:'#5d4532',t:'bark',den:2.5,r:.95},endgrain:{c:'#caa070',t:'rings',r:.9},
 plank:{c:'#d4a86e',t:'grain',den:2,r:.8},sawdust:{c:'#d8b47c',t:'noise',r:1},
 claygood:{c:'#a7663f',t:'noise',r:1},brickgood:{c:'#a9492f',t:'noise',r:.95,den:3},
 charcoal:{c:'#1d1b1a',r:.85},leather:{c:'#6c4a31',t:'noise',r:.8},
 herb:{c:'#5e8f3b',r:.9},herb2:{c:'#86a845',r:.9},glaze:{c:'#3f6f8f',r:.25},glaze2:{c:'#b8863a',r:.3},
 cork:{c:'#a8865a',r:.9},glassgood:{c:'#cfeef5',o:.45,r:.1},bamboo:{c:'#9bb04a',r:.6},
 stoneblock:{c:'#b0a998',t:'stone',den:3,r:.9},ore:{c:'#8a5a3a',t:'noise',r:.9},gold:{c:'#e0b040',r:.3,m:.9},silver:{c:'#c8ccd2',r:.3,m:.9},iron:{c:'#6e7378',r:.5,m:.7},
 marble:{c:'#ece8e0',t:'noise',r:.45},parchment:{c:'#efe2c0',r:.9},wine:{c:'#5a1424',r:.15},pulp:{c:'#ece9dc',r:.95},molten:{c:'#ff7a20',e:1.8},sand:{c:'#dcc898',t:'noise',r:1},
 soil:{c:'#4a3524',t:'noise',r:1},turf:{c:'#4f7a34',t:'noise',r:1},fibre:{c:'#d8cba0',t:'weave',r:1},flour:{c:'#f0e8d8',r:1},redcloth:{c:'#a8322a',t:'weave',r:1},
 bluecloth:{c:'#2f5d8a',t:'weave',r:1},goldcloth:{c:'#d8b84a',t:'weave',r:.8},canvasart:{c:'#ffffff',t:'art',r:.9},chalk:{c:'#2c3430',r:.9},roast:{c:'#7a3e1e',r:.6},plate:{c:'#d8d4cc',r:.4},crystalm:{c:'#c9a0ff',e:1.2,o:.85},pearl:{c:'#f2ede3',r:.2,m:.15},shell:{c:'#ebc6ad',t:'noise',r:.5},
 water:{c:'#7fc9e8',o:.6,r:.05},tinct1:{c:'#b8452c',o:.85,r:.1},tinct2:{c:'#3e8f55',o:.85,r:.1},tinct3:{c:'#5a49a8',o:.85,r:.1},
 fallback:{c:'#ff00ff'}
};
const RACES={
 dwarves:{label:'Dwarves',env:{bg:'#1c1713',sky:'#ffe2b8',ground:'#3b2d21',sun:'#ffd7a3',sunI:1.5,hemiI:.7,floor:'#4d473f',ft:'stone',grid:0x000000},
  slots:{wood:{c:'#8d5f36',t:'grain',den:1.6,r:.8},darkwood:{c:'#553823',t:'grain',den:1.6,r:.8},
   metal:{c:'#8c9299',t:'brushed',r:.45,m:.8},darkmetal:{c:'#40444a',t:'brushed',r:.55,m:.7},
   brass:{c:'#c89b3c',t:'brushed',r:.35,m:.9},copper:{c:'#b86a3c',t:'brushed',r:.4,m:.85},
   stone:{c:'#8a857d',t:'stone',den:1.2,r:.95},darkstone:{c:'#57524b',t:'stone',den:1.2,r:.95},
   brick:{c:'#9a4a32',t:'brick',r:.9},clay:{c:'#a87450',t:'noise',r:1},soot:{c:'#211d1a',r:1},
   cloth:{c:'#9b3326',t:'weave',r:1},rope:{c:'#a88a5a',t:'weave',r:1},
   fire:{c:'#ff8a2a',e:2.2},ember:{c:'#ff5a1a',e:1.6},aether:{c:'#5fe6ff',e:1.6},rune:{c:'#b36bff',e:2},
   liquid:{c:'#d0702a',e:.5,o:.85},glass:{c:'#d8f0f4',o:.28,r:.05}}},
 aliens:{label:'Aliens',env:{bg:'#b9d2e8',sky:'#ffffff',ground:'#8aa0b5',sun:'#ffffff',sunI:1.05,hemiI:.6,floor:'#dfe6ec',fog:[1.5,3.6],ft:'cloud',grid:0x335577},
  slots:{wood:{c:'#e6eaed',t:'panel',den:1.4,r:.35,m:.1},darkwood:{c:'#3b4048',t:'panel',den:1.4,r:.5,m:.2},
   metal:{c:'#c3cad1',t:'brushed',r:.3,m:.8},darkmetal:{c:'#4b525b',t:'brushed',r:.4,m:.7},
   brass:{c:'#ff7a1a',r:.45},copper:{c:'#18b3a6',r:.35,m:.3},
   stone:{c:'#a7a8a4',t:'concrete'},darkstone:{c:'#6d6f72',t:'concrete'},
   brick:{c:'#d5dce0',t:'tile',r:.3},clay:{c:'#b8bcbc',t:'noise'},soot:{c:'#2a2e33'},
   cloth:{c:'#2d6f8e',t:'weave'},rope:{c:'#ff7a1a'},
   fire:{c:'#4aa8ff',e:1.3},ember:{c:'#2a6bff',e:1.8},aether:{c:'#5dff8a',e:1.8},rune:{c:'#6ff3ff',e:2},
   liquid:{c:'#5dff8a',e:.9,o:.85},glass:{c:'#e6f6ff',o:.22,r:.03}}},
 kaijin:{label:'Kaijin',env:{bg:'#0e3340',sky:'#9fe6ff',ground:'#173a3a',sun:'#d8fff6',sunI:.95,hemiI:.6,floor:'#7f7862',fog:[.75,2.3],ft:'sand',grid:0x003344},
  slots:{wood:{c:'#a3241d',t:'lacquer',r:.25,m:.05},darkwood:{c:'#1e1616',t:'lacquer',r:.25},
   metal:{c:'#8f6b3b',t:'brushed',r:.4,m:.8},darkmetal:{c:'#4b3a26',t:'verdigris',r:.6,m:.5},
   brass:{c:'#d0a452',t:'brushed',r:.3,m:.9},copper:{c:'#4f9a86',t:'verdigris',r:.6,m:.3},
   stone:{c:'#7b8984',t:'stone'},darkstone:{c:'#46524f',t:'stone'},
   brick:{c:'#cf7a62',t:'coral'},clay:{c:'#c49f86',t:'noise'},soot:{c:'#1f2526'},
   cloth:{c:'#efe6d2',t:'weave'},rope:{c:'#d8c49a',t:'weave'},
   fire:{c:'#ffb36b',e:2.2},ember:{c:'#ff7a4a',e:1.8},aether:{c:'#9ff7e6',e:1.6},rune:{c:'#ff8fc8',e:1.8},
   liquid:{c:'#b8e8ff',e:.7,o:.85},glass:{c:'#dff4f0',o:.3}}}
};
const spec=(race,slot)=>RACES[race].slots[slot]||SHARED[slot]||SHARED.fallback;

/* ---------- procedural textures ---------- */
function mkCanvas(w,h){const c=document.createElement('canvas');c.width=w;c.height=h||w;return c;}
function texFrom(c,rep=true){const t=new THREE.CanvasTexture(c);if(rep){t.wrapS=t.wrapT=THREE.RepeatWrapping;}t.encoding=THREE.sRGBEncoding;t.anisotropy=4;return t;}
const gray=v=>{v=Math.max(0,Math.min(255,v|0));return `rgb(${v},${v},${v})`;};
const GEN={
 noise(g,s,r){g.fillStyle=gray(225);g.fillRect(0,0,s,s);for(let i=0;i<900;i++){g.fillStyle=gray(170+r()*85);const z=1+r()*2.5;g.fillRect(r()*s,r()*s,z,z);}},
 grain(g,s,r){g.fillStyle=gray(215);g.fillRect(0,0,s,s);for(let i=0;i<60;i++){g.fillStyle=gray(150+r()*90);g.fillRect(0,r()*s,s,.6+r()*2.2);}
  g.strokeStyle='rgba(90,90,90,.35)';g.lineWidth=1;for(let i=0;i<10;i++){const y0=r()*s;g.beginPath();for(let x=0;x<=s;x+=8)g.lineTo(x,y0+Math.sin(x*.05+i)*3);g.stroke();}
  for(let k=0;k<2;k++){const x=r()*s,y=r()*s;g.strokeStyle='rgba(80,80,80,.45)';for(let j=1;j<5;j++){g.beginPath();g.ellipse(x,y,j*4,j*1.6,0,0,TAU);g.stroke();}}},
 bark(g,s,r){g.fillStyle=gray(170);g.fillRect(0,0,s,s);for(let i=0;i<80;i++){g.fillStyle=gray(80+r()*120);g.fillRect(r()*s,0,1+r()*4,s);}for(let i=0;i<40;i++){g.fillStyle=gray(60+r()*40);g.fillRect(r()*s,r()*s,2+r()*4,6+r()*14);}},
 rings(g,s,r){g.fillStyle=gray(225);g.fillRect(0,0,s,s);const c=s/2;for(let k=c;k>2;k-=3+r()*3){g.strokeStyle=`rgba(110,110,110,${.25+r()*.3})`;g.lineWidth=1+r();g.beginPath();g.arc(c,c,k,0,TAU);g.stroke();}g.strokeStyle='rgba(70,70,70,.9)';g.lineWidth=6;g.beginPath();g.arc(c,c,c-3,0,TAU);g.stroke();},
 brick(g,s,r){g.fillStyle=gray(235);g.fillRect(0,0,s,s);const bh=s/8,bw=s/4;for(let row=0;row<8;row++){const off=(row%2)*bw/2;for(let col=-1;col<5;col++){const x=col*bw+off;g.fillStyle=gray(150+r()*70);g.fillRect(x+1.5,row*bh+1.5,bw-3,bh-3);for(let i=0;i<10;i++){g.fillStyle=gray(120+r()*60);g.fillRect(x+2+r()*(bw-5),row*bh+2+r()*(bh-5),1.5,1.5);}}}},
 stone(g,s,r){g.fillStyle=gray(120);g.fillRect(0,0,s,s);let y=0;while(y<s){const h=Math.min(s-y,18+r()*22);let x=-r()*30;while(x<s){const w=24+r()*36;g.fillStyle=gray(175+r()*55);g.fillRect(x+1.5,y+1.5,w-3,h-3);for(let i=0;i<16;i++){g.fillStyle=gray(140+r()*80);g.fillRect(x+r()*w,y+r()*h,1.5,1.5);}x+=w;}y+=h;}},
 brushed(g,s,r){g.fillStyle=gray(220);g.fillRect(0,0,s,s);for(let i=0;i<220;i++){g.fillStyle=gray(185+r()*70);g.fillRect(0,r()*s,s,.6+r());}},
 panel(g,s,r){g.fillStyle=gray(240);g.fillRect(0,0,s,s);for(let i=0;i<300;i++){g.fillStyle=gray(228+r()*20);g.fillRect(r()*s,r()*s,2,2);}g.fillStyle=gray(150);g.fillRect(0,0,s,1.5);g.fillRect(0,0,1.5,s);g.fillRect(0,s/2,s,1);g.fillStyle=gray(175);for(const [x,y] of [[6,6],[s-6,6],[6,s-6],[s-6,s-6],[6,s/2+5],[s-6,s/2+5]]){g.beginPath();g.arc(x,y,1.6,0,TAU);g.fill();}},
 tile(g,s,r){g.fillStyle=gray(170);g.fillRect(0,0,s,s);const n=4,t=s/n;for(let i=0;i<n;i++)for(let j=0;j<n;j++){g.fillStyle=gray(225+r()*25);g.fillRect(i*t+1.5,j*t+1.5,t-3,t-3);}},
 concrete(g,s,r){GEN.noise(g,s,r);g.strokeStyle='rgba(120,120,120,.35)';g.strokeRect(.5,.5,s-1,s-1);},
 lacquer(g,s,r){const gr=g.createLinearGradient(0,0,s,s);gr.addColorStop(0,gray(250));gr.addColorStop(.5,gray(225));gr.addColorStop(1,gray(250));g.fillStyle=gr;g.fillRect(0,0,s,s);for(let i=0;i<40;i++){g.fillStyle=`rgba(255,255,255,${r()*.1})`;g.fillRect(r()*s,0,1,s);}},
 verdigris(g,s,r){g.fillStyle=gray(215);g.fillRect(0,0,s,s);for(let i=0;i<60;i++){g.fillStyle=`rgba(${110+r()*40|0},${200+r()*55|0},${180+r()*40|0},.35)`;g.beginPath();g.arc(r()*s,r()*s,2+r()*8,0,TAU);g.fill();}},
 coral(g,s,r){g.fillStyle=gray(225);g.fillRect(0,0,s,s);const bh=s/6;for(let row=0;row<6;row++){g.fillStyle=gray(185);g.fillRect(0,row*bh,s,1.5);}for(let i=0;i<160;i++){g.fillStyle=gray(150+r()*60);g.beginPath();g.arc(r()*s,r()*s,.8+r()*2.2,0,TAU);g.fill();}},
 weave(g,s,r){g.fillStyle=gray(215);g.fillRect(0,0,s,s);for(let i=0;i<s;i+=4){g.fillStyle=gray(190+r()*30);g.fillRect(i,0,2,s);g.fillStyle=gray(200+r()*30);g.fillRect(0,i,s,2);}},
 sand(g,s,r){g.fillStyle=gray(220);g.fillRect(0,0,s,s);for(let i=0;i<1400;i++){g.fillStyle=gray(170+r()*85);g.fillRect(r()*s,r()*s,1.2,1.2);}g.strokeStyle='rgba(150,150,150,.3)';for(let i=0;i<5;i++){g.beginPath();const y=r()*s;for(let x=0;x<=s;x+=6)g.lineTo(x,y+Math.sin(x*.08+i)*4);g.stroke();}},
 art(g,s,r){const gr=g.createLinearGradient(0,0,0,s);gr.addColorStop(0,'#8fc3e8');gr.addColorStop(.6,'#f2d9a8');g.fillStyle=gr;g.fillRect(0,0,s,s);g.fillStyle='#f6e08a';g.beginPath();g.arc(s*.72,s*.32,10,0,TAU);g.fill();g.fillStyle='#4f7a46';g.beginPath();g.moveTo(0,s*.7);for(let x=0;x<=s;x+=8)g.lineTo(x,s*.62+Math.sin(x*.06)*10);g.lineTo(s,s);g.lineTo(0,s);g.fill();g.fillStyle='#365a34';g.beginPath();g.moveTo(0,s*.85);for(let x=0;x<=s;x+=8)g.lineTo(x,s*.8+Math.sin(x*.09+2)*6);g.lineTo(s,s);g.lineTo(0,s);g.fill();g.strokeStyle='#6b4a2a';g.lineWidth=6;g.strokeRect(3,3,s-6,s-6);},
 cloud(g,s,r){g.fillStyle=gray(236);g.fillRect(0,0,s,s);for(let i=0;i<40;i++){const x=r()*s,y=r()*s,rad=6+r()*16;const gr=g.createRadialGradient(x,y,0,x,y,rad);const w=r()<.5;gr.addColorStop(0,w?'rgba(255,255,255,.7)':'rgba(200,200,210,.35)');gr.addColorStop(1,'rgba(255,255,255,0)');g.fillStyle=gr;g.fillRect(x-rad,y-rad,rad*2,rad*2);}}
};
const TEX={};
function texFor(gen){if(!TEX[gen]){const c=mkCanvas(128);let h=0;for(const ch of gen)h=h*31+ch.charCodeAt(0);GEN[gen](c.getContext('2d'),128,rng(h));TEX[gen]=texFrom(c);}return TEX[gen];}
let WTEX=null;
function waterTex(){if(WTEX)return WTEX;const c=mkCanvas(64,128),g=c.getContext('2d'),r=rng(5);for(let i=0;i<60;i++){g.fillStyle=`rgba(255,255,255,${.25+r()*.6})`;g.fillRect(r()*64,r()*128,1+r()*2.5,10+r()*30);}WTEX=texFrom(c);WTEX.userData={key:'water'};return WTEX;}

/* ---------- sprite textures ---------- */
function rgbA(hex,a){const c=new THREE.Color(hex);return `rgba(${c.r*255|0},${c.g*255|0},${c.b*255|0},${a})`;}
function drawRune(col,v){const c=mkCanvas(64),g=c.getContext('2d');g.strokeStyle=rgbA(col,1);g.lineWidth=4;g.lineCap='round';g.shadowColor=col;g.shadowBlur=10;
 const P=[[[32,8,32,56],[32,20,46,8],[32,32,46,20]],[[22,8,22,56],[22,8,44,30],[44,30,22,40]],[[20,56,32,8],[32,8,44,56],[24,36,40,36]],[[32,8,32,56],[18,18,46,46],[46,18,18,46]]][v%4];
 g.beginPath();for(const [a,b,c2,d] of P){g.moveTo(a,b);g.lineTo(c2,d);}g.stroke();g.stroke();return c;}
function holoPanel(col,label){const c=mkCanvas(128,96),g=c.getContext('2d');g.fillStyle='rgba(8,30,40,.55)';g.fillRect(4,4,120,88);g.fillStyle=rgbA(col,.14);g.fillRect(4,4,120,88);g.strokeStyle=rgbA(col,.95);g.lineWidth=2;g.strokeRect(4,4,120,88);
 g.fillStyle=rgbA(col,1);g.font='bold 20px monospace';g.fillText(label,12,32);for(let i=0;i<6;i++){const h=10+((i*37)%40);g.fillRect(12+i*18,82-h,12,h);}for(let y=4;y<92;y+=4){g.fillStyle=rgbA(col,.07);g.fillRect(4,y,120,1);}return c;}
const SDRAW={
 glow(col){const c=mkCanvas(64),g=c.getContext('2d');const gr=g.createRadialGradient(32,32,0,32,32,32);gr.addColorStop(0,rgbA(col,1));gr.addColorStop(.25,rgbA(col,.5));gr.addColorStop(1,rgbA(col,0));g.fillStyle=gr;g.fillRect(0,0,64,64);return c;},
 flame(col){const c=mkCanvas(64,128),g=c.getContext('2d');g.beginPath();g.moveTo(32,124);g.bezierCurveTo(2,110,8,70,32,6);g.bezierCurveTo(56,70,62,110,32,124);g.closePath();const gr=g.createRadialGradient(32,100,2,32,88,72);gr.addColorStop(0,'rgba(255,255,240,1)');gr.addColorStop(.25,rgbA(col,.95));gr.addColorStop(1,rgbA(col,0));g.fillStyle=gr;g.fill();return c;},
 smoke(col){const c=mkCanvas(64),g=c.getContext('2d'),r=rng(7);for(let i=0;i<7;i++){const x=20+r()*24,y=20+r()*24,rad=10+r()*12;const gr=g.createRadialGradient(x,y,0,x,y,rad);gr.addColorStop(0,rgbA(col,.4));gr.addColorStop(1,rgbA(col,0));g.fillStyle=gr;g.fillRect(0,0,64,64);}return c;},
 spark(col){const c=mkCanvas(32),g=c.getContext('2d');const gr=g.createRadialGradient(16,16,0,16,16,16);gr.addColorStop(0,'rgba(255,255,255,1)');gr.addColorStop(.2,rgbA(col,.9));gr.addColorStop(1,rgbA(col,0));g.fillStyle=gr;g.fillRect(0,0,32,32);g.strokeStyle='rgba(255,255,255,.8)';g.lineWidth=1.5;g.beginPath();g.moveTo(16,3);g.lineTo(16,29);g.moveTo(3,16);g.lineTo(29,16);g.stroke();return c;},
 dust(col){const c=mkCanvas(32),g=c.getContext('2d');const gr=g.createRadialGradient(16,16,0,16,16,15);gr.addColorStop(0,rgbA(col,.95));gr.addColorStop(.5,rgbA(col,.5));gr.addColorStop(1,rgbA(col,0));g.fillStyle=gr;g.fillRect(0,0,32,32);return c;},
 bubble(col){const c=mkCanvas(32),g=c.getContext('2d');g.strokeStyle=rgbA(col,.95);g.lineWidth=2;g.beginPath();g.arc(16,16,12,0,TAU);g.fillStyle=rgbA(col,.15);g.fill();g.stroke();g.fillStyle='rgba(255,255,255,.9)';g.beginPath();g.arc(11,11,3,0,TAU);g.fill();return c;},
 shide(){const c=mkCanvas(32,80),g=c.getContext('2d');g.fillStyle='#fbfaf2';for(const [x,y,w,h] of [[9,0,14,20],[14,19,14,20],[4,38,14,20],[12,57,14,22]])g.fillRect(x,y,w,h);g.fillStyle='rgba(0,0,0,.15)';for(const y of [19,38,57])g.fillRect(4,y,24,1.2);return c;},
 mol(col){const c=mkCanvas(96),g=c.getContext('2d');const P=[[48,48],[24,30],[72,30],[48,80],[20,66],[78,68]];g.strokeStyle=rgbA(col,.8);g.lineWidth=3;g.shadowColor=col;g.shadowBlur=8;g.beginPath();for(let i=1;i<P.length;i++){g.moveTo(P[0][0],P[0][1]);g.lineTo(P[i][0],P[i][1]);}g.stroke();for(const [x,y] of P){g.fillStyle=rgbA(col,.95);g.beginPath();g.arc(x,y,7,0,TAU);g.fill();}return c;}
};
const SPR=new Map();
function sprTex(type,col='#ffffff'){const k=type+col;if(SPR.has(k))return SPR.get(k);let c;
 if(type.startsWith('rune'))c=drawRune(col,+type.slice(4)||0);else if(type.startsWith('holo|'))c=holoPanel(col,type.slice(5));else c=SDRAW[type](col);
 const t=texFrom(c,false);t.userData={key:k};SPR.set(k,t);return t;}

/* ---------- materials & geometry ---------- */
const MAT=new Map();
function mat(race,slot){const k=race+':'+slot;if(MAT.has(k))return MAT.get(k);const s=spec(race,slot);let m;
 if(s.e)m=new THREE.MeshStandardMaterial({color:s.c,emissive:s.c,emissiveIntensity:s.e,roughness:.5,transparent:!!s.o,opacity:s.o||1});
 else m=new THREE.MeshStandardMaterial({color:s.c,roughness:s.r??.8,metalness:s.m||0,map:s.t?texFor(s.t):null,transparent:s.o!=null,opacity:s.o??1,depthWrite:s.o==null});
 m.name=slot;MAT.set(k,m);return m;}
const GHOST=new THREE.MeshStandardMaterial({color:'#a8d6ff',transparent:true,opacity:.25,depthWrite:false,roughness:.4,emissive:'#3a6fa0',emissiveIntensity:.35});
function boxGeo(w,h,d,den){const g=new THREE.BoxGeometry(w,h,d);const uv=g.attributes.uv;const dims=[[d,h],[d,h],[w,d],[w,d],[w,h],[w,h]];for(let f=0;f<6;f++)for(let v=0;v<4;v++){const i=f*4+v;uv.setXY(i,uv.getX(i)*dims[f][0]*den,uv.getY(i)*dims[f][1]*den);}return g;}
function cylGeo(rt,rb,h,seg,den,open=false,ts=0,tl=TAU){const g=new THREE.CylinderGeometry(rt,rb,h,seg,1,open,ts,tl);const uv=g.attributes.uv;const n=(seg+1)*2,cu=tl*Math.max(rt,rb)*den,cv=h*den;for(let i=0;i<n;i++)uv.setXY(i,uv.getX(i)*cu,uv.getY(i)*cv);return g;}
function sphGeo(r,ws,hs,ts,tl,den){const g=new THREE.SphereGeometry(r,ws,hs,0,TAU,ts,tl);const uv=g.attributes.uv;for(let i=0;i<uv.count;i++)uv.setXY(i,uv.getX(i)*TAU*r*den,uv.getY(i)*PI*r*den);return g;}

/* ---------- the kit: shared builder with three animation layers ---------- */
class Kit{
 constructor(race,ghost){Object.assign(this,{race,ghost,root:new THREE.Group(),spins:[],acts:[],fx:[],flames:[],lights:[]});this.cur=this.root;}
 M(s){return this.ghost?GHOST:mat(this.race,s);}
 den(s){return spec(this.race,s).den||1.3;}
 col(s){return spec(this.race,s).c;}
 put(o,x=0,y=0,z=0){o.position.set(x,y,z);if(o.isMesh){o.castShadow=!this.ghost;o.receiveShadow=true;}this.cur.add(o);return o;}
 mesh(geo,s,x,y,z){return this.put(new THREE.Mesh(geo,this.M(s)),x,y,z);}
 box(w,h,d,s,x=0,y=0,z=0){return this.mesh(boxGeo(w,h,d,this.den(s)),s,x,y+h/2,z);}
 cyl(rt,rb,h,s,x=0,y=0,z=0,seg=14,open=false){return this.mesh(cylGeo(rt,rb,h,seg,this.den(s),open),s,x,y+h/2,z);}
 rod(r,len,s,x,y,z,axis='x',seg=12){const m=this.cyl(r,r,len,s,x,y-len/2,z,seg);if(axis==='x')m.rotation.z=PI/2;if(axis==='z')m.rotation.x=PI/2;return m;}
 sph(r,s,x,y,z,o={}){return this.mesh(sphGeo(r,o.ws||14,o.hs||9,o.ts||0,o.tl||PI,this.den(s)),s,x,y,z);}
 tor(R,r,s,x,y,z,arc=TAU,seg=24){return this.mesh(new THREE.TorusGeometry(R,r,6,seg,arc),s,x,y,z);}
 tube(pts,r,s,seg=24){const c=new THREE.CatmullRomCurve3(pts.map(p=>V(p[0],p[1],p[2])));return this.mesh(new THREE.TubeGeometry(c,seg,r,6,false),s,0,0,0);}
 lump(r,s,x,y,z){const m=this.mesh(new THREE.DodecahedronGeometry(r),s,x,y,z);m.rotation.set(x*7,z*5,x+z);return m;}
 beam(a,b,t,s){const A=V(...a),B=V(...b);const m=this.mesh(boxGeo(t,A.distanceTo(B),t,this.den(s)),s,0,0,0);m.position.copy(A).add(B).multiplyScalar(.5);m.quaternion.setFromUnitVectors(V(0,1,0),B.clone().sub(A).normalize());return m;}
 dbl(geo,s,x,y,z){let m=this.M(s);if(!this.ghost){m=m.clone();m.side=THREE.DoubleSide;}const o=this.put(new THREE.Mesh(geo,m),x,y,z);if(!this.ghost)o.userData.ownMat=true;return o;}
 log(len,r,x,y,z){const g=cylGeo(r,r,len,14,this.den('bark'));const m=this.ghost?GHOST:[mat(this.race,'bark'),mat(this.race,'endgrain'),mat(this.race,'endgrain')];const o=this.put(new THREE.Mesh(g,m),x,y,z);o.rotation.z=PI/2;return o;}
 grp(x=0,y=0,z=0){const g=new THREE.Group();g.position.set(x,y,z);this.cur.add(g);return g;}
 into(g,f){const p=this.cur;this.cur=g;f(g);this.cur=p;return g;}
 spin(o,axis,speed){this.spins.push({o,axis,speed});return o;}
 act(o){this.acts.push(o);return o;}
 sprite(type,color,x,y,z,w,h=w,o={}){if(this.ghost)return;const m=new THREE.SpriteMaterial({map:sprTex(type,color),transparent:true,depthWrite:false,blending:o.normal?THREE.NormalBlending:THREE.AdditiveBlending,opacity:o.opacity??1});
  const sp=new THREE.Sprite(m);sp.scale.set(w,h,1);this.put(sp,x,y,z);sp.userData={w,h,flick:o.flicker||0,seed:hash(x*9+y*7+z*3)*100,base:o.opacity??1};if(o.flicker)this.flames.push(sp);if(o.active!==false)this.acts.push(sp);}
 emit(o){if(this.ghost)return;const g=this.grp(o.x,o.y,o.z);const tex=sprTex(o.type,o.color);const parts=[];for(let i=0;i<o.n;i++){const sp=new THREE.Sprite(new THREE.SpriteMaterial({map:tex,transparent:true,depthWrite:false,blending:o.normal?THREE.NormalBlending:THREE.AdditiveBlending}));g.add(sp);parts.push(sp);}
  this.fx.push({g,parts,o,seed:hash(o.x*3+o.z*11+o.y)*50});if(o.active!==false)this.acts.push(g);}
 light(x,y,z,color,i=1.2,dist=2.5){if(this.ghost)return;const a=new THREE.Object3D();this.put(a,x,y,z);this.lights.push({a,color,i,dist});}
 water(w,y0,y1,x,z){if(this.ghost)return;const m=new THREE.MeshBasicMaterial({color:'#cfefff',map:waterTex(),transparent:true,opacity:.8,depthWrite:false,side:THREE.DoubleSide});const p=new THREE.Mesh(new THREE.PlaneGeometry(w,y0-y1),m);p.userData.ownMat=true;this.put(p,x,(y0+y1)/2,z);this.act(p);}
}

/* ---------- shapes (race shape language) ---------- */
function polyPts(t){if(t==='pent')return [0,1,2,3,4].map(i=>[Math.sin(i*TAU/5),Math.cos(i*TAU/5)]);if(t==='hex')return [0,1,2,3,4,5].map(i=>[Math.cos(i*TAU/6),Math.sin(i*TAU/6)]);if(t==='trap')return [[-1,-1],[1,-1],[.62,1],[-.62,1]];return [[-1,-1],[1,-1],[1,1],[-1,1]];}
function fitPts(t,w,d){const p=polyPts(t);let x0=1e9,x1=-1e9,y0=1e9,y1=-1e9;for(const [x,y] of p){x0=Math.min(x0,x);x1=Math.max(x1,x);y0=Math.min(y0,y);y1=Math.max(y1,y);}return p.map(([x,y])=>[((x-x0)/(x1-x0)-.5)*w,((y-y0)/(y1-y0)-.5)*d]);}
function shapeOf(t,w,d){const hw=w/2,hd=d/2,s=new THREE.Shape();
 if(t==='circle'){s.absellipse(0,0,hw,hd,0,TAU,false,0);return s;}
 if(t==='stadium'||t==='round'){const r=Math.max(.001,t==='stadium'?Math.min(hw,hd)-.0005:Math.min(hw,hd)*.4);s.moveTo(-hw+r,-hd);s.lineTo(hw-r,-hd);s.absarc(hw-r,-hd+r,r,-PI/2,0,false);s.lineTo(hw,hd-r);s.absarc(hw-r,hd-r,r,0,PI/2,false);s.lineTo(-hw+r,hd);s.absarc(-hw+r,hd-r,r,PI/2,PI,false);s.lineTo(-hw,-hd+r);s.absarc(-hw+r,-hd+r,r,PI,PI*1.5,false);return s;}
 let p;if(t==='oct'){const c=Math.min(hw,hd)*.38;p=[[-hw+c,-hd],[hw-c,-hd],[hw,-hd+c],[hw,hd-c],[hw-c,hd],[-hw+c,hd],[-hw,hd-c],[-hw,-hd+c]];}else p=fitPts(t,w,d);
 p.forEach(([x,y],i)=>i?s.lineTo(x,y):s.moveTo(x,y));s.closePath();return s;}
Kit.prototype.slab=function(t,w,d,h,s,x=0,y=0,z=0,o={}){const b=Math.min(o.bevel||0,h/2.2,Math.min(w,d)/4);const sh=shapeOf(t,w-2*b,d-2*b);if(o.hole)sh.holes.push(new THREE.Path(shapeOf(t,o.hole[0],o.hole[1]).getPoints(48)));
 const g=new THREE.ExtrudeGeometry(sh,{depth:Math.max(.002,h-2*b),bevelEnabled:b>0,bevelThickness:b,bevelSize:b,bevelSegments:1,curveSegments:t==='circle'?12:t==='stadium'||t==='round'?3:1});g.rotateX(-PI/2);g.translate(0,b,0);
 const uv=g.attributes.uv,dn=this.den(s);for(let i=0;i<uv.count;i++)uv.setXY(i,uv.getX(i)*dn,uv.getY(i)*dn);return this.mesh(g,s,x,y,z);};
Kit.prototype.band=function(t,w,d,h,s,x,y,z,th=.02){return this.slab(t,w,d,h,s,x,y,z,{hole:[w-2*th,d-2*th]});};

/* ---------- painted prop sprites ---------- */
const LQ=['#c0442c','#3e9f5a','#6a52c8','#e0a030','#2aa0c0'];
const OL='rgba(24,16,10,.8)',GL='rgba(214,238,246,.92)';
function rr(g,x,y,w,h,r){g.beginPath();g.moveTo(x+r,y);g.arcTo(x+w,y,x+w,y+h,r);g.arcTo(x+w,y+h,x,y+h,r);g.arcTo(x,y+h,x,y,r);g.arcTo(x,y,x+w,y,r);g.closePath();}
function fs(g,f,lw=2.5){g.fillStyle=f;g.fill();if(lw>.2){g.strokeStyle=OL;g.lineWidth=lw;g.stroke();}}
function liq(g,c,y,h){g.save();g.clip();g.fillStyle=c;g.fillRect(0,y,200,h);g.fillStyle='rgba(255,255,255,.3)';g.fillRect(0,y,200,2);g.restore();}
function hl(g,x,y,r){g.strokeStyle='rgba(255,255,255,.85)';g.lineWidth=3;g.beginPath();g.arc(x,y,r,PI*1.1,PI*1.45);g.stroke();}
const PSIZE={bottle:[48,96],flask:[56,80],vial:[20,72],jar:[56,64],pot:[56,72],herbs:[48,88],candle:[24,56],lampD:[40,72],lampK:[48,72],lampA:[28,64],crystal:[56,64],glowcap:[56,48],kelp:[48,128],coral:[64,64],cloud:[96,56],saw:[40,96],hammer:[32,80],tongs:[32,96],axe:[40,88],chisel:[16,72],peel:[36,110],signR:[56,64],signH:[60,54],signM:[56,56],scroll:[48,60],ofuda:[24,72],pad:[48,60],shell:[48,40],chips:[72,24],gauge:[48,48],sake:[40,72]};
const PAINT={
 bottle(g,w,h,c){rr(g,18,26,12,28,3);fs(g,GL);g.beginPath();g.arc(24,70,19,0,TAU);fs(g,GL);g.beginPath();g.arc(24,70,17,0,TAU);liq(g,c,66,30);rr(g,16,14,16,13,3);fs(g,'#9a7448');hl(g,24,70,12);},
 flask(g,w,h,c){const p=()=>{g.beginPath();g.moveTo(22,12);g.lineTo(34,12);g.lineTo(34,32);g.lineTo(52,74);g.lineTo(4,74);g.lineTo(22,32);g.closePath();};p();fs(g,GL);p();liq(g,c,50,26);p();g.strokeStyle=OL;g.lineWidth=2.5;g.stroke();rr(g,20,6,16,8,3);fs(g,'#555c66');g.strokeStyle='rgba(255,255,255,.85)';g.lineWidth=3;g.beginPath();g.moveTo(14,66);g.lineTo(22,48);g.stroke();},
 vial(g,w,h,c){const p=()=>rr(g,5,10,10,58,5);p();fs(g,GL,2);p();liq(g,c,34,40);p();g.strokeStyle=OL;g.lineWidth=2;g.stroke();rr(g,4,4,12,8,2);fs(g,c,2);},
 jar(g,w,h,c){const p=()=>rr(g,6,16,44,44,9);p();fs(g,GL);p();liq(g,c,30,40);p();g.strokeStyle=OL;g.lineWidth=2.5;g.stroke();rr(g,8,6,40,12,4);fs(g,'#6b4a30');rr(g,15,36,26,14,2);fs(g,'#efe2c0',1.5);},
 pot(g,w,h,c){g.beginPath();g.moveTo(18,6);g.lineTo(38,6);g.lineTo(36,14);g.bezierCurveTo(56,24,56,58,40,68);g.lineTo(16,68);g.bezierCurveTo(0,58,0,24,20,14);g.closePath();fs(g,c);g.strokeStyle='rgba(255,255,255,.55)';g.lineWidth=2;g.beginPath();g.moveTo(8,40);g.lineTo(48,40);g.moveTo(9,46);g.lineTo(47,46);g.stroke();hl(g,28,40,18);},
 herbs(g){g.strokeStyle='#7a6040';g.lineWidth=2;g.beginPath();g.moveTo(24,0);g.lineTo(24,16);g.stroke();const cs=['#5e8f3b','#86a845','#4c7a30','#9ab85a'];for(let i=0;i<9;i++){g.save();g.translate(24,18);g.rotate(-.5+i*.125);g.beginPath();g.ellipse(0,32,6,24,0,0,TAU);fs(g,cs[i%4],1.5);g.restore();}rr(g,17,14,14,8,3);fs(g,'#b8925a',1.5);},
 candle(g){rr(g,6,18,12,36,3);fs(g,'#efe3c4');g.strokeStyle='#222';g.lineWidth=2;g.beginPath();g.moveTo(12,18);g.lineTo(12,10);g.stroke();},
 lampD(g){g.strokeStyle='#333';g.lineWidth=2;g.beginPath();g.moveTo(20,0);g.lineTo(20,10);g.stroke();rr(g,10,18,20,34,4);fs(g,'rgba(255,170,70,.98)');g.strokeStyle='#2b2723';g.lineWidth=3;g.beginPath();g.moveTo(20,18);g.lineTo(20,52);g.moveTo(10,35);g.lineTo(30,35);g.stroke();rr(g,6,10,28,10,3);fs(g,'#3d3a36');rr(g,8,50,24,8,2);fs(g,'#3d3a36');},
 lampK(g){g.strokeStyle='#222';g.lineWidth=2;g.beginPath();g.moveTo(24,0);g.lineTo(24,8);g.stroke();g.beginPath();g.ellipse(24,38,20,26,0,0,TAU);fs(g,'#d8352a');g.strokeStyle='rgba(0,0,0,.25)';g.lineWidth=1.5;for(let y=20;y<60;y+=6){const dx=20*Math.sqrt(Math.max(0,1-((y-38)/26)**2));g.beginPath();g.moveTo(24-dx,y);g.lineTo(24+dx,y);g.stroke();}g.beginPath();g.arc(24,38,8,0,TAU);fs(g,'#f6efe0',1.5);rr(g,14,8,20,7,2);fs(g,'#1d1616');rr(g,14,62,20,7,2);fs(g,'#1d1616');},
 lampA(g){rr(g,9,24,10,38,3);fs(g,'#4b525b');rr(g,6,18,16,8,3);fs(g,'#ff7a1a');g.beginPath();g.arc(14,16,8,PI,0);g.closePath();fs(g,'#8ff6ff');},
 crystal(g,w,h,c){for(const [x,y,hw,b] of [[28,4,8,60],[14,20,7,62],[42,18,7,62],[20,34,6,62],[36,30,6,62]]){g.beginPath();g.moveTo(x,y);g.lineTo(x+hw,y+12);g.lineTo(x+hw*.8,b);g.lineTo(x-hw*.8,b);g.lineTo(x-hw,y+12);g.closePath();fs(g,c,2);g.fillStyle='rgba(255,255,255,.35)';g.beginPath();g.moveTo(x,y);g.lineTo(x+hw,y+12);g.lineTo(x,y+40);g.closePath();g.fill();}},
 glowcap(g){const C=[[16,22,12,46],[36,14,15,46],[46,30,8,46]];for(const [x,y,r,b] of C){rr(g,x-3,y,6,b-y,2);fs(g,'#e8e0c8',1.5);}for(const [x,y,r] of C){g.beginPath();g.ellipse(x,y,r,r*.6,0,PI,TAU);g.closePath();fs(g,'#4fe0d0',2);g.fillStyle='rgba(255,255,255,.75)';g.beginPath();g.arc(x-r*.3,y-r*.3,2,0,TAU);g.arc(x+r*.3,y-r*.25,1.5,0,TAU);g.fill();}},
 kelp(g){const cs=['#3f6b2a','#5a8a34','#2f5a2a'];for(let j=0;j<3;j++){const x0=12+j*12;g.strokeStyle=cs[j];g.lineWidth=7-j;g.beginPath();g.moveTo(x0,128);for(let y=128;y>8+j*14;y-=8)g.lineTo(x0+Math.sin(y*.09+j*2)*6,y);g.stroke();g.fillStyle=cs[j];for(let y=110;y>20+j*14;y-=18){g.beginPath();g.ellipse(x0+Math.sin(y*.09+j*2)*6+5,y,6,3,.6,0,TAU);g.fill();}}},
 coral(g){const br=(x,y,a,l,d)=>{if(d>3)return;const x2=x+Math.sin(a)*l,y2=y-Math.cos(a)*l;g.beginPath();g.moveTo(x,y);g.lineTo(x2,y2);g.stroke();br(x2,y2,a-.45,l*.72,d+1);br(x2,y2,a+.4,l*.7,d+1);};g.strokeStyle=OL;g.lineWidth=9;br(32,64,0,20,0);g.strokeStyle='#ef7f78';g.lineWidth=6;br(32,64,0,20,0);},
 cloud(g){for(const [x,y,r] of [[30,34,20],[52,28,24],[72,36,18],[46,42,18]]){const gr=g.createRadialGradient(x,y,0,x,y,r);gr.addColorStop(0,'rgba(255,255,255,.95)');gr.addColorStop(.6,'rgba(244,248,255,.8)');gr.addColorStop(1,'rgba(255,255,255,0)');g.fillStyle=gr;g.beginPath();g.arc(x,y,r,0,TAU);g.fill();}},
 saw(g){rr(g,12,4,16,22,5);fs(g,'#8a5a32');g.beginPath();g.moveTo(10,24);g.lineTo(30,24);g.lineTo(26,92);g.lineTo(14,92);g.closePath();fs(g,'#b8bfc6');},
 hammer(g){rr(g,13,24,6,54,3);fs(g,'#8a5a32');rr(g,4,6,24,18,3);fs(g,'#5a5f66');},
 tongs(g){g.strokeStyle=OL;g.lineWidth=6;g.beginPath();g.moveTo(10,4);g.lineTo(18,60);g.lineTo(12,92);g.moveTo(22,4);g.lineTo(14,60);g.lineTo(20,92);g.stroke();g.strokeStyle='#6a7078';g.lineWidth=3.5;g.stroke();g.beginPath();g.arc(16,60,3,0,TAU);fs(g,'#c89b3c',1.5);},
 axe(g){rr(g,17,8,6,78,3);fs(g,'#8a5a32');g.beginPath();g.moveTo(22,10);g.quadraticCurveTo(40,12,38,34);g.lineTo(22,28);g.closePath();fs(g,'#9aa1a8');},
 chisel(g){rr(g,4,4,8,26,3);fs(g,'#8a5a32');g.beginPath();g.moveTo(5,30);g.lineTo(11,30);g.lineTo(10,68);g.lineTo(6,68);g.closePath();fs(g,'#9aa1a8',2);},
 peel(g){rr(g,15,4,6,62,3);fs(g,'#8a5a32');rr(g,4,62,28,44,8);fs(g,'#a8794a');},
 signR(g){g.beginPath();g.moveTo(4,6);g.lineTo(52,6);g.lineTo(52,36);g.quadraticCurveTo(52,56,28,62);g.quadraticCurveTo(4,56,4,36);g.closePath();fs(g,'#c89b3c',3);g.strokeStyle='#8f55e6';g.lineWidth=4;g.beginPath();g.moveTo(28,14);g.lineTo(28,50);g.moveTo(28,22);g.lineTo(40,14);g.moveTo(28,32);g.lineTo(40,24);g.stroke();},
 signH(g){g.beginPath();g.moveTo(30,4);g.lineTo(56,50);g.lineTo(4,50);g.closePath();fs(g,'#ff7a1a',3);g.beginPath();g.moveTo(30,14);g.lineTo(48,45);g.lineTo(12,45);g.closePath();fs(g,'#1e2226',0);g.fillStyle='#ff7a1a';rr(g,27,22,6,14,2);g.fill();g.beginPath();g.arc(30,40,3,0,TAU);g.fill();},
 signM(g){g.beginPath();g.arc(28,28,24,0,TAU);fs(g,'#b8231d',3);g.strokeStyle='#f6efe0';g.lineWidth=4;g.beginPath();for(let i=0;i<3;i++){g.moveTo(10,20+i*8);g.quadraticCurveTo(19,12+i*8,28,20+i*8);g.quadraticCurveTo(37,28+i*8,46,20+i*8);}g.stroke();},
 scroll(g){rr(g,8,8,32,46,3);fs(g,'#efe2c0');rr(g,4,4,40,8,4);fs(g,'#a8794a');rr(g,4,50,40,8,4);fs(g,'#a8794a');g.strokeStyle='rgba(60,40,20,.6)';g.lineWidth=2;for(let y=18;y<46;y+=6){g.beginPath();g.moveTo(13,y);g.lineTo(35,y);g.stroke();}},
 ofuda(g){rr(g,3,2,18,68,1);fs(g,'#fbf7ea',2);g.fillStyle='#c8281e';g.fillRect(7,8,10,10);g.strokeStyle='#222';g.lineWidth=2;g.beginPath();g.moveTo(12,24);g.lineTo(12,62);g.moveTo(8,34);g.lineTo(16,34);g.moveTo(8,48);g.lineTo(16,44);g.stroke();},
 pad(g){rr(g,4,4,40,52,6);fs(g,'#3b4048');rr(g,9,10,30,36,2);fs(g,'#0f3a44',1);g.strokeStyle='#6ff3ff';g.lineWidth=2;for(let y=16;y<42;y+=6){g.beginPath();g.moveTo(13,y);g.lineTo(13+((y*7)%22),y);g.stroke();}},
 shell(g){g.beginPath();g.moveTo(24,38);for(let i=0;i<=8;i++){const a=PI+i*PI/8;g.lineTo(24+Math.cos(a)*22,30+Math.sin(a)*26);}g.closePath();fs(g,'#f0cdb5');g.strokeStyle='rgba(140,90,70,.6)';g.lineWidth=1.5;for(let i=1;i<8;i++){const a=PI+i*PI/8;g.beginPath();g.moveTo(24,36);g.lineTo(24+Math.cos(a)*20,30+Math.sin(a)*23);g.stroke();}},
 chips(g){const r=rng(3);for(let i=0;i<14;i++){g.beginPath();g.ellipse(6+r()*60,10+r()*10,3+r()*5,2+r()*2,r()*3,0,TAU);fs(g,i%2?'#d9b27a':'#c49a62',1);}},
 gauge(g){g.beginPath();g.arc(24,24,20,0,TAU);fs(g,'#c89b3c',3);g.beginPath();g.arc(24,24,14,0,TAU);fs(g,'#f4ecd8',1);g.strokeStyle='#b33';g.lineWidth=2.5;g.beginPath();g.moveTo(24,24);g.lineTo(33,16);g.stroke();},
 sake(g){g.beginPath();g.moveTo(16,4);g.lineTo(24,4);g.lineTo(24,20);g.bezierCurveTo(38,30,38,66,30,70);g.lineTo(10,70);g.bezierCurveTo(2,66,2,30,16,20);g.closePath();fs(g,'#f2ede3');g.fillStyle='#2f5f8f';g.fillRect(6,46,28,6);}
};
function propTex(t,c){const k='P'+t+(c||'');if(SPR.has(k))return SPR.get(k);const [w,h]=PSIZE[t];const cv=mkCanvas(w*2,h*2),g=cv.getContext('2d');g.scale(2,2);g.lineJoin='round';g.lineCap='round';PAINT[t](g,w,h,c);const tx=texFrom(cv,false);tx.userData={a:w/h,key:k};SPR.set(k,tx);return tx;}
Kit.prototype.prop=function(t,x,y,z,h,o={}){if(this.ghost)return;const tex=propTex(t,o.c),soft=t==='cloud';const sp=new THREE.Sprite(new THREE.SpriteMaterial({map:tex,alphaTest:soft?0:.3,transparent:soft,depthWrite:!soft,opacity:o.opacity??1}));sp.center.set(.5,o.hang?1:0);sp.scale.set(h*tex.userData.a,h,1);this.put(sp,x,y,z);if(o.active)this.acts.push(sp);
 if(o.glow)this.sprite('glow',o.glow,x,y+(o.hang?-h*.5:h*.5),z,h*1.5,h*1.5,{opacity:.55,active:false});};

/* ---------- shared props ---------- */
function planks(k,x,z,len,layers,cols=3,y0=0){for(let i=0;i<layers;i++)for(let j=0;j<cols;j++){const jt=(hash(i*7+j*3+x*13+z)-.5)*.04;k.box(len,.03,.095,'plank',x+jt,y0+i*.032,z+(j-(cols-1)/2)*.1);}}
function logPile(k,x,z,len,rows=2){const r=.09;let c=0;for(let row=0;row<rows;row++){const m=rows-row;for(let i=0;i<m;i++)k.log(len,r,x+(hash(c+++x)-.5)*.06,r+row*r*1.7,z+(i-(m-1)/2)*r*2.05);}}
function dustPile(k,x,z,r){k.sph(r,'sawdust',x,0,z,{tl:PI/2}).scale.y=.32;}
function sawdust(k,x,y,z){k.emit({type:'dust',color:'#ecd09a',normal:true,x,y,z,n:10,life:1.1,vel:[0,.12,.1],spread:.08,drift:.3,g:.25,size:[.04,.07],opacity:.9});}
function table(k,x,z,w,dd,h,top,leg){k.box(w,.06,dd,top,x,h-.06,z);const lx=w/2-.06,lz=dd/2-.06;for(const sx of[-1,1])for(const sz of[-1,1])k.box(.06,h-.06,.06,leg,x+sx*lx,0,z+sz*lz);k.box(w-.14,.04,.04,leg,x,.12,z+lz);k.box(w-.14,.04,.04,leg,x,.12,z-lz);}
function rtable(k,x,z,w,dd,h){if(k.race==='kaijin'){table(k,x,z,w,dd,h,'darkwood','wood');k.box(w+.03,.02,dd+.03,'brass',x,h-.08,z);}
 else if(k.race==='aliens'){table(k,x,z,w,dd,h,'wood','darkmetal');for(const s of[-1,1])k.box(w+.004,.02,.012,'brass',x,h-.045,z+s*dd/2);}
 else table(k,x,z,w,dd,h,'wood','darkwood');}
function bricks(k,x,z,layers=4){for(let l=0;l<layers;l++)for(let i=0;i<3;i++){if(l%2)k.box(.075,.05,.24,'brickgood',x+(i-1)*.085,l*.052,z);else k.box(.24,.05,.075,'brickgood',x,l*.052,z+(i-1)*.085);}}
function clayPile(k,x,z,r=.17){k.sph(r,'claygood',x,0,z,{tl:PI/2}).scale.y=.5;k.sph(.04,'claygood',x+r+.04,.04,z+.03);k.sph(.035,'claygood',x+r*.6,.035,z+r);}
function vase(k,x,y,z,h,s){const pts=[[0,0],[.45,0],[.55,.08],[.72,.35],[.62,.7],[.35,.85],[.32,.95],[.42,1],[0,1]].map(p=>new THREE.Vector2(p[0]*h*.5,p[1]*h));k.mesh(new THREE.LatheGeometry(pts,16),s,x,y,z);}
function pots(k,x,z){vase(k,x-.08,0,z,.18,'glaze');vase(k,x+.08,0,z+.03,.14,'glaze2');vase(k,x,0,z-.09,.22,'claygood');}
function coalBin(k,x,z,s=1){if(k.race==='kaijin')k.cyl(.15*s,.12*s,.17*s,'rope',x,0,z,14);else if(k.race==='aliens'){k.box(.3*s,.17*s,.24*s,'darkmetal',x,0,z);k.box(.31*s,.02,.25*s,'brass',x,.17*s,z);}else{k.box(.3*s,.17*s,.24*s,'darkwood',x,0,z);k.box(.31*s,.025,.02,'darkmetal',x,.11*s,z+.12*s);}
 for(let i=0;i<9;i++)k.lump(.04*s,'charcoal',x+(hash(i*3.1+x)-.5)*.2*s,.17*s+hash(i*7.3)*.03,z+(hash(i*5.7+z)-.5)*.15*s);}
function bottle(k,x,y,z,h,ls){k.cyl(.028,.028,h*.7,'glass',x,y,z,10);k.cyl(.023,.023,h*.55,ls,x,y+.003,z,10);k.cyl(.01,.014,h*.25,'glass',x,y+h*.7,z,8);k.cyl(.012,.012,.02,'cork',x,y+h*.93,z,6);}
function basket(k,x,z,f){if(k.race==='aliens'){k.box(.26,.14,.2,'darkmetal',x,0,z);k.box(.265,.02,.205,'brass',x,.14,z);}else k.cyl(.13,.1,.14,'rope',x,0,z,14);
 for(let i=0;i<6;i++)k.sph(.045,f||(i%2?'herb':'herb2'),x+(hash(i+x)-.5)*.14,.15+hash(i*2.2)*.03,z+(hash(i*3.3+z)-.5)*.1,{ws:8,hs:6});}
function crate(k,x,z){k.box(.3,.16,.24,k.race==='aliens'?'wood':'darkwood',x,0,z);if(k.race==='aliens')k.box(.302,.02,.242,'brass',x,.12,z);for(let i=0;i<6;i++)k.cyl(.02,.02,.08,'glass',x-.09+(i%3)*.09,.15,z-.05+Math.floor(i/3)*.1,8);}
function rack(k,x,z){const fr=k.race==='aliens'?'wood':'darkwood',side=k.race==='kaijin'?'wood':fr;for(const q of[-1,1])k.box(.03,.42,.16,side,x+q*.2,0,z);for(const y of[.02,.24])k.box(.42,.02,.16,fr,x,y,z);
 for(const y of[.04,.26])for(let i=0;i<4;i++){const xx=x-.14+i*.093;if(k.race==='kaijin')k.prop(i%2?'sake':'jar',xx,y,z,.12,{c:'#f2ede3'});else k.prop(i%3?'bottle':'flask',xx,y,z,.13,{c:LQ[(i+(y>.1?2:0))%5]});}}
function fan(k,x,y,z,r,blade,hub,nb=6,speed=10){const g=k.grp(x,y,z);k.into(g,()=>{for(let i=0;i<nb;i++){const b=k.grp();b.rotation.z=i*TAU/nb;k.into(b,()=>{const m=k.box(.07,r*.82,.012,blade,0,.02,0);m.rotation.y=.5;});}k.rod(r*.22,.08,hub,0,0,0,'z');});k.spin(g,'z',speed);return g;}

/* ======================= SAW BENCH ======================= */
function sawbuck(k,x,z){const a=.55,L=.82;for(const s of[-1,1]){const m=k.box(.07,L,.07,'darkwood',x,.4-L/2,z);m.rotation.x=s*a;}
 if(k.race==='aliens'){k.rod(.05,.1,'copper',x,.4,z,'x');for(const s of[-1,1])k.box(.09,.05,.09,'brass',x,0,z+s*.215);}
 else if(k.race==='kaijin'){k.tor(.05,.016,'rope',x,.4,z).rotation.y=PI/2;for(const s of[-1,1])k.box(.085,.05,.085,'darkwood',x,0,z+s*.215);}
 else k.rod(.025,.1,'brass',x,.4,z,'x');}
function handSaw(k,x,yc,z,r){const yb=yc+r*.35;
 if(k.race==='dwarves'){k.box(.008,.035,.5,'metal',x,yb-.017,z);for(const s of[-1,1])k.box(.03,.25,.03,'darkwood',x,yb-.03,z+s*.26);k.box(.03,.03,.56,'darkwood',x,yb+.2,z);k.rod(.006,.5,'rope',x,yb+.15,z,'z');k.box(.012,.012,.08,'brass',x,yb+.15,z+.03);k.sprite('rune1',k.col('rune'),x+.03,yb+.21,z,.08,.08,{opacity:.9});}
 else if(k.race==='aliens'){k.rod(.022,.26,'brass',x,yb+.24,z+.12,'z');k.box(.05,.05,.12,'wood',x,yb+.19,z+.04);k.cyl(.03,.02,.07,'copper',x,yb+.13,z);k.act(k.cyl(.006,.006,.14,'fire',x,yb,z));k.sprite('glow',k.col('fire'),x,yb+.03,z,.22,.22,{flicker:.4});k.emit({type:'spark',color:k.col('fire'),x,y:yb,z,n:12,life:.6,vel:[0,.5,0],spread:.04,drift:.9,g:2.2,size:[.035,.015]});}
 else{k.box(.006,.09,.4,'metal',x,yb-.06,z-.04);k.rod(.02,.26,'rope',x,yb-.015,z+.29,'z');k.tor(.022,.006,'brass',x,yb-.015,z+.17);}}
function bladeDisc(k,r){const R=k.race;k.cyl(r,r,.012,R==='aliens'?'copper':'metal',0,-.006,0,32).rotation.x=PI/2;
 for(let i=0;i<20;i++){const a=i*TAU/20;const t=k.box(.03,.035,.008,'metal',Math.cos(a)*r,Math.sin(a)*r-.0175,0);t.rotation.z=a+.6;}
 k.rod(.05,.03,'brass',0,0,0,'z');
 if(R==='aliens')k.act(k.tor(r,.008,'fire',0,0,0,TAU,48));else if(R==='dwarves')k.act(k.tor(r*.6,.006,'rune',0,0,.008,TAU,40));else k.sph(.03,'pearl',0,0,.02);}
function lineShaft(k,x0,x1,z,y,xs){const cx=(x0+x1)/2;for(const xx of[x0,x1])k.box(.06,y,.08,'darkwood',xx,0,z);const g=k.grp(cx,y,z);k.into(g,()=>{k.rod(.022,x1-x0,'darkmetal',0,0,0,'x');for(const xx of xs)k.rod(.065,.03,'brass',xx-cx,0,0,'x');k.rod(.06,.03,'brass',x1-cx-.05,0,0,'x');});k.spin(g,'x',4);}
function driveWheel(k,x,z,r){const R=k.race,cy=r+.07;const g=k.grp(x,cy,z);
 if(R==='dwarves'){for(const s of[-1,1]){k.box(.08,cy+.04,.08,'darkwood',x,0,z+s*.16);k.box(.1,.04,.1,'brass',x,cy+.02,z+s*.16);}k.rod(.025,.4,'darkmetal',x,cy,z,'z');
  k.into(g,()=>{k.tor(r,.04,'darkmetal',0,0,0,TAU,40);for(let i=0;i<3;i++){const sp=k.box(.045,2*r-.06,.03,'darkmetal',0,-(r-.03),0);sp.rotation.z=i*PI/3;}k.rod(.07,.09,'brass',0,0,0,'z');
   k.act(k.tor(r-.055,.012,'rune',0,0,.03,TAU,40));for(let i=0;i<6;i++){const a=i*TAU/6+PI/6;k.sprite('rune'+(i%4),k.col('rune'),Math.cos(a)*(r-.055),Math.sin(a)*(r-.055),.05,.08,.08);}k.rod(.06,.03,'darkmetal',0,0,.12,'z');});
  k.light(x,cy,z+.35,k.col('rune'),.9,2);k.spin(g,'z',2.2);}
 else if(R==='aliens'){k.box(.32,.06,.36,'darkmetal',x,0,z);k.beam([x,.06,z-.12],[x,cy,z-.12],.05,'darkwood');k.rod(.025,.28,'metal',x,cy,z,'z');
  for(const s of[-1,1])k.tor(r,.035,'wood',x,cy,z+s*.09,TAU,40);k.tor(r+.005,.02,'brass',x,cy,z,TAU,40);for(let i=0;i<8;i++){const a=i*TAU/8;k.box(.02,.02,.18,'wood',x+Math.cos(a)*r,cy+Math.sin(a)*r-.01,z);}
  fan(k,x,cy,z,r,'copper','darkwood',6,7);k.act(k.sph(.045,'fire',x,cy,z+.05));k.sprite('glow',k.col('fire'),x,cy,z+.12,.4,.4,{flicker:.3,opacity:.8});
  k.sprite('holo|RPM 1.2k',k.col('rune'),x-r*.9,cy+.28,z+.18,.24,.18,{opacity:.95,normal:true});k.rod(.06,.03,'darkmetal',x,cy,z+.14,'z');k.light(x,cy,z+.35,k.col('fire'),1.1,2.2);}
 else{for(const s of[-1,1]){k.box(.08,cy+.05,.08,'wood',x,0,z+s*.17);k.box(.11,.03,.11,'darkwood',x,cy+.05,z+s*.17);}k.rod(.025,.42,'metal',x,cy,z,'z');
  k.box(2*r+.14,.1,.32,'stone',x,0,z);k.box(2*r+.06,.006,.26,'water',x,.095,z);
  k.into(g,()=>{for(const s of[-1,1]){k.tor(r,.022,'wood',0,0,s*.09,TAU,36);for(let i=0;i<2;i++){const sp=k.box(.03,2*r,.02,'darkwood',0,-r,s*.09);sp.rotation.z=i*PI/2+PI/4;}}
   for(let i=0;i<12;i++){const a=i*TAU/12;const p=k.box(.02,.11,.2,'darkwood',Math.cos(a)*(r-.05),Math.sin(a)*(r-.05)-.055,0);p.rotation.z=a-PI/2;}k.rod(.05,.24,'brass',0,0,0,'z');});
  const chx=x-r*.45,cty=cy+r+.02;k.box(.16,.04,.42,'darkwood',chx,cty,z-.21);k.box(.05,cty,.05,'wood',chx,0,z-.4);
  k.water(.13,cty,.1,chx,z+.01);k.emit({type:'bubble',color:'#e2f7ff',normal:true,x:chx,y:.12,z:z+.02,n:10,life:.8,vel:[0,.35,.05],spread:.1,drift:.4,g:1.2,size:[.03,.05]});
  k.spin(g,'z',-1.4);}
 return cy;}
/* ======================= KILN ======================= */
function blower(k,bx,z,tx){const R=k.race;const dl=bx-.24-tx;if(dl>.02)k.rod(.04,dl,R==='aliens'?'darkmetal':'darkmetal',tx+dl/2,.12,z,'x');
 if(R==='dwarves'){for(const sx of[-1,1])for(const sz of[-1,1])k.box(.04,.08,.04,'darkwood',bx+sx*.2,0,z+sz*.12);k.box(.5,.03,.32,'darkwood',bx,.08,z);k.box(.44,.12,.28,'leather',bx+.02,.11,z);const t=k.box(.5,.03,.32,'darkwood',bx,.24,z);t.rotation.z=-.18;
  k.cyl(.02,.045,.16,'brass',bx-.3,.06,z).rotation.z=-PI/2;k.box(.06,.62,.06,'darkwood',bx+.18,0,z+.22);
  const g=k.grp(bx+.18,.56,z+.27);k.into(g,()=>{k.tor(.14,.015,'darkmetal',0,0,0);for(let i=0;i<2;i++){const sp=k.box(.02,.28,.015,'darkmetal',0,-.14,0);sp.rotation.z=i*PI/2;}k.rod(.012,.08,'brass',.12,0,.04,'z');});k.spin(g,'z',3);
  k.beam([bx+.18,.46,z+.22],[bx+.15,.27,z+.08],.02,'darkmetal');}
 else if(R==='aliens'){k.box(.42,.1,.4,'darkmetal',bx,0,z);for(const s of[-1,1])k.tor(.22,.04,'wood',bx,.36,z+s*.08,TAU,36);k.tor(.225,.02,'brass',bx,.36,z,TAU,36);for(let i=0;i<8;i++){const a=i*TAU/8;k.box(.02,.02,.16,'wood',bx+Math.cos(a)*.22,.35+Math.sin(a)*.22,z);}
  k.box(.08,.14,.08,'darkwood',bx,.1,z);fan(k,bx,.36,z,.22,'copper','darkwood',7,12);k.act(k.box(.025,.015,.005,'aether',bx+.15,.06,z+.2));}
 else{k.box(.5,.55,.32,'wood',bx,0,z);k.box(.56,.04,.38,'darkwood',bx,.55,z);k.box(.52,.02,.34,'brass',bx,.52,z);k.tor(.17,.02,'brass',bx,.3,z+.165);k.cyl(.17,.17,.01,'soot',bx,.295,z+.155).rotation.x=PI/2;fan(k,bx,.3,z+.17,.17,'metal','brass',5,6);}}
/* ======================= ALEMBIC ======================= */
function glassware(k,bx,rx,fy,th,z){const fr=.085,fc=fy+fr;k.sph(fr,'glass',bx,fc,z,{ws:18,hs:12});k.sph(fr*.9,'liquid',bx,fc,z,{ws:18,hs:10,ts:PI*.45,tl:PI*.55});
 const ny=fc+fr*.85;k.cyl(.022,.028,.07,'glass',bx,ny,z,10);const hy=ny+.105;k.sph(.04,'glass',bx,hy,z,{ws:14,hs:10});
 k.tube([[bx+.03,hy,z],[bx+.12,hy+.02,z],[(bx+rx)/2+.05,hy-.06,z],[rx-.01,th+.17,z],[rx,th+.12,z]],.011,'glass',30);
 const rr=.06;k.sph(rr,'glass',rx,th+rr,z,{ws:14,hs:10});k.sph(rr*.88,'liquid',rx,th+rr,z,{ws:14,hs:8,ts:PI*.6,tl:PI*.4});k.tor(.04,.01,'darkwood',rx,th+.008,z).rotation.x=PI/2;
 k.emit({type:'bubble',color:k.col('liquid'),x:bx,y:fc-.035,z,n:6,life:.9,vel:[0,.1,0],spread:.07,drift:.02,size:[.014,.024],opacity:.9});k.sprite('glow',k.col('liquid'),bx,fc,z,.3,.3,{opacity:.45,flicker:.15});}
function alembicMech(k,x,z){const R=k.race;
 if(R==='dwarves'){k.box(.32,.08,.32,'darkstone',x,0,z);k.cyl(.075,.075,.68,'copper',x,.08,z,18);for(const yy of[.2,.45,.7])k.tor(.078,.01,'brass',x,yy,z).rotation.x=PI/2;
  const pts=[];for(let j=0;j<=40;j++){const a=j/40*TAU*3;pts.push([x+Math.cos(a)*.11,.12+j/40*.3,z+Math.sin(a)*.11]);}k.tube(pts,.01,'copper',120);
  k.box(.035,.14,.01,'glass',x,.48,z+.076);k.act(k.box(.025,.1,.006,'aether',x,.5,z+.075));k.sprite('glow',k.col('aether'),x,.55,z+.1,.25,.25,{opacity:.6});k.sph(.08,'brass',x,.76,z,{tl:PI/2});
  const g=k.grp(x,.82,z);k.into(g,()=>{for(let i=0;i<3;i++){const b=k.box(.18,.008,.035,'brass',0,0,0);b.rotation.y=i*PI/3;}k.sprite('rune3',k.col('rune'),0,.05,0,.06,.06);});k.spin(g,'y',3);
  k.tube([[x-.07,.62,z],[x-.2,.62,z],[x-.3,.55,z]],.012,'copper');}
 else if(R==='aliens'){k.box(.42,.4,.4,'wood',x,0,z);k.box(.425,.03,.405,'brass',x,.3,z);k.box(.3,.12,.01,'darkwood',x,.08,z+.2);for(let j=0;j<3;j++)k.act(k.box(.03,.02,.006,j?'aether':'fire',x-.08+j*.08,.16,z+.206));
  k.sph(.16,'glass',x,.4,z,{tl:PI/2});const g=k.grp(x,.44,z);k.into(g,()=>{for(let i=0;i<2;i++){const b=k.box(.26,.02,.03,'copper',0,-.01,0);b.rotation.y=i*PI/2;}for(let i=0;i<4;i++){const a=i*PI/2;k.cyl(.016,.016,.07,'liquid',Math.cos(a)*.11,-.02,Math.sin(a)*.11,8);}k.rod(.03,.05,'darkwood',0,0,0,'y');});k.spin(g,'y',12);
  k.sprite('holo|8.4k',k.col('rune'),x-.1,.72,z+.15,.22,.16,{opacity:.95,normal:true});}
 else{k.box(.46,.06,.26,'darkwood',x,0,z);for(const s of[-1,1]){k.box(.05,.78,.05,'wood',x,0,z+s*.1);k.box(.08,.03,.08,'darkwood',x,.78,z+s*.1);}k.rod(.015,.26,'brass',x,.44,z,'z');
  const g=k.grp(x,.44,z);k.into(g,()=>{k.tor(.28,.016,'metal',0,0,0,TAU,40);for(let i=0;i<4;i++){const sp=k.box(.012,.56,.012,'metal',0,-.28,0);sp.rotation.z=i*PI/4;}for(let i=0;i<8;i++){const a=i*TAU/8;k.sph(.03,'pearl',Math.cos(a)*.28,Math.sin(a)*.28,0,{ws:10,hs:8});}
   k.cyl(.075,.075,.012,'pearl',0,-.006,.012).rotation.x=PI/2;k.cyl(.068,.068,.014,'darkwood',.035,-.007,.016).rotation.x=PI/2;});k.spin(g,'z',.8);
  k.sprite('glow',k.col('aether'),x,.44,z+.06,.36,.36,{opacity:.65,flicker:.2});}}
/* ======================= race bases & dressing ======================= */
function plinth(k,w,d,x,z,lv=2){const hs=[.08,.07,.06];let y=0;for(let i=0;i<lv;i++){k.slab('oct',w-i*.16,d-i*.16,hs[i],i%2?'stone':'darkstone',x,y,z,{bevel:.012});y+=hs[i];}const ww=w-(lv-1)*.16,dd=d-(lv-1)*.16;k.act(k.band('oct',ww+.012,dd+.012,.014,'rune',x,y-.035,z,.012));return y;}
function hover(k,t,w,d,x,z){k.slab(t,w*.86,d*.86,.04,'darkmetal',x,0,z);k.act(k.slab(t,w*.93,d*.93,.012,'rune',x,.038,z));k.slab(t,w,d,.05,'wood',x,.05,z,{bevel:.018});return .1;}
function dais(k,w,d,x,z,lv=2,t='pent'){let y=0;const hs=[.07,.06,.05];for(let i=0;i<lv;i++){const ww=w-i*.24,dd=d-i*.2;k.slab(t,ww,dd,hs[i],i%2?'brick':'stone',x,y,z,{bevel:.01});k.slab(t,ww+.05,dd+.05,.026,'darkwood',x,y+hs[i]-.018,z);y+=hs[i]+.008;}return y;}
function roof(k,w,d,x,y,z){k.slab('round',w,d,.03,'darkwood',x,y,z,{bevel:.01});k.slab('round',w*.7,d*.55,.04,'darkwood',x,y+.03,z,{bevel:.014});k.band('round',w*.7+.01,d*.55+.01,.012,'wood',x,y+.03,z,.01);k.box(w*.5,.03,.05,'wood',x,y+.07,z);for(const q of[-1,1])k.box(.05,.04,.06,'brass',x+q*w*.25,y+.07,z);
 for(const sx of[-1,1])for(const sz of[-1,1]){const t=k.cyl(0,.02,.09,'brass',x+sx*(w/2-.03),y+.005,z+sz*(d/2-.03),6);t.rotation.z=-sx*.9;t.rotation.x=sz*.9;}}
function dress(k,w,d,x,z,n){k.decorN=(k.decorN||0)+Math.min(5,1+n);}

/* ======================= SAW BENCH: one saw per placement ======================= */
function sawGoods(k,n){if(n===1)return;['planks','logs','chips'].concat(n>=4?['planks']:[]).concat(n===5?['logs','planks']:[]).forEach(t=>k.defer(t));}
function cradle(k,x,y,z,r=.14){const c=k.tor(r,.025,'brass',x,y,z,PI);c.rotation.set(0,PI/2,PI);}
function sawBase(n,W){const L=W-.15,r=[0,0,0,.36,.4,.42][n],dx=L/2-r-.1,pe=dx-r-.05;return {L,r,dx,pe,cxb:(-L/2+pe)/2,Lb:pe+L/2,Dd:n===5?1.75:1.05,zc:n===5?-.58:-.4};}
function sawS1(k){const z0=-.05;sawbuck(k,-.5,z0);sawbuck(k,.5,z0);k.box(1,.04,.04,'darkwood',0,.14,z0);k.log(1.65,.11,0,.52,z0);k.box(.004,.06,.2,'soot',.12,.58,z0);handSaw(k,.12,.52,z0,.11);dustPile(k,.12,z0,.2);sawdust(k,.12,.45,z0+.12);k.defer('planks');k.defer('chips');}
function sawDwarves(k,n,W,D){
 if(n===1){sawS1(k);k.cyl(.09,.1,.12,'darkwood',-.82,0,.3,10);k.prop('axe',-.82,.12,.3,.28);dress(k,1.6,.6,0,-.05,1,W,D);return;}
 if(n===2){const z0=-.3;k.slab('oct',1.8,.68,.1,'wood',0,.4,z0,{bevel:.02});for(const s of[-1,1])k.slab('oct',.34,.56,.4,'stone',s*.62,0,z0,{bevel:.015});
  k.log(1.55,.11,0,.61,z0);for(const s of[-1,1])k.box(.04,.12,.26,'darkmetal',s*.5,.5,z0);k.box(.004,.06,.2,'soot',.15,.67,z0);handSaw(k,.15,.61,z0,.11);dustPile(k,.15,z0+.42,.18);sawdust(k,.15,.55,z0+.12);
  for(const s of[-1,1])k.box(.06,.86,.06,'darkwood',s*.85,0,-.88);k.box(1.76,.05,.05,'darkwood',0,.81,-.88);
  [['saw',-.55,.32],['hammer',-.25,.22],['axe',0,.28],['tongs',.25,.3],['chisel',.45,.18]].forEach(([t,x,h])=>k.prop(t,x,.81,-.86,h,{hang:1}));
  k.prop('lampD',.68,.81,-.84,.2,{hang:1,glow:'#ffa040'});dress(k,1.8,.7,0,z0,2,W,D);sawGoods(k,n,W,D,.62);return;}
 const {r,dx,pe,cxb,Lb,Dd,zc,L}=sawBase(n,W);const top=plinth(k,Lb,Dd,cxb,zc,n===5?3:2);const bx0=-L/2+.14,bx1=pe-.12,sx=bx0+(bx1-bx0)*.55,ry=.44;
 for(const s of[-1,1]){k.box(bx1-bx0,.06,.06,'darkmetal',(bx0+bx1)/2,ry,zc+s*.17);for(let xx=bx0+.05;xx<=bx1;xx+=.55)k.slab('oct',.1,.1,ry-top,'stone',xx,top,zc+s*.17);}
 const cy=driveWheel(k,dx,zc,r);
 if(n===3){k.log((bx1-bx0)*.8,.12,(bx0+bx1)/2,ry+.18,zc);k.box(.4,.004,.012,'soot',sx+.2,ry+.3,zc);k.box(.07,.66,.006,'metal',sx,.18,zc);k.box(.035,.035,.32,'darkwood',sx,.84,zc);k.box(.03,.03,.2,'darkwood',sx,top+.02,zc);
  k.box(dx-sx+.05,.05,.07,'darkwood',(sx+dx)/2,.84,zc);k.slab('oct',.09,.09,.84-top,'darkwood',bx1+.06,top,zc);k.box(.1,.06,.1,'brass',bx1+.06,.82,zc);k.beam([dx,cy+r*.55,zc+.06],[dx,.85,zc+.06],.03,'darkmetal');sawdust(k,sx,ry+.06,zc+.1);dustPile(k,sx,zc+.3,.14);}
 else if(n===4){k.log((bx1-bx0)*.8,.12,(bx0+bx1)/2,ry+.18,zc);for(const s of[-1,1]){k.slab('oct',.09,.09,.86-top,'darkwood',sx,top,zc+s*.3);k.box(.11,.04,.11,'brass',sx,.84,zc+s*.3);}k.box(.1,.06,.72,'darkwood',sx,.84,zc);
  k.box(.03,.03,.48,'metal',sx,.74,zc);k.box(.03,.03,.48,'metal',sx,.24,zc);for(let j=-2;j<=2;j++)k.box(.05,.5,.004,'metal',sx,.26,zc+j*.07);
  lineShaft(k,sx-.15,pe-.02,zc,.24,[sx]);k.beam([pe-.07,.24,zc+.12],[dx,cy,zc+.12],.025,'leather');sawdust(k,sx,ry+.06,zc+.12);dustPile(k,sx,zc+.32,.14);}
 else{const g=k.grp(sx,.46,zc);k.into(g,()=>bladeDisc(k,.38));k.spin(g,'z',-9);k.tor(.43,.035,'darkmetal',sx,.46,zc,PI,8);k.tor(.45,.012,'brass',sx,.46,zc,PI,8);
  k.log(sx-.05-bx0,.13,(bx0+sx-.05)/2,ry+.19,zc);for(const s of[-1,1])k.box(bx1-sx-.1,.1,.09,'plank',(sx+bx1)/2+.05,ry+.06,zc+s*.05);
  lineShaft(k,bx0+.3,pe-.02,zc,.22,[sx]);k.box(.03,.24,.012,'leather',sx,.22,zc+.07);k.beam([pe-.07,.22,zc+.12],[dx,cy,zc+.12],.025,'leather');sawdust(k,sx+.05,.55,zc+.14);
  const tb=cxb-.3,tz=zc-Dd/2+.24;k.box(1.3,.62,.05,'darkwood',tb,top,tz);[['saw',-.5,.3],['axe',-.25,.28],['hammer',0,.22],['tongs',.25,.3],['chisel',.45,.16]].forEach(([t,x,h])=>k.prop(t,tb+x,top+.6,tz+.04,h,{hang:1}));
  for(const s of[-1,1]){const lx=cxb+s*(Lb/2-.3),lz=zc+Dd/2-.3;k.box(.05,.85-top,.05,'darkwood',lx,top,lz);k.box(.16,.03,.03,'darkwood',lx-s*.06,.82,lz);k.prop('lampD',lx-s*.12,.81,lz,.18,{hang:1,glow:'#ffa040'});}}
 k.prop('signR',cxb,0,zc+Dd/2+.04,.2);dress(k,Lb,Dd,cxb,zc,n,W,D);sawGoods(k,n,W,D,n===5?.95:.62);}
function sawAliens(k,n,W,D){
 if(n===1){const z0=-.05;hover(k,'stadium',1.85,.6,0,z0);for(const s of[-1,1]){k.slab('stadium',.14,.26,.26,'darkwood',s*.5,.1,z0,{bevel:.03});cradle(k,s*.5,.5,z0);}k.log(1.6,.11,0,.53,z0);k.box(.004,.06,.2,'soot',.12,.6,z0);handSaw(k,.12,.53,z0,.11);sawdust(k,.12,.46,z0+.12);
  k.defer('planks');k.prop('signH',-.8,.1,.15,.12);k.prop('cloud',-.7,0,.42,.2);k.prop('cloud',.9,0,-.42,.18);return;}
 if(n===2){const z0=-.3;k.slab('stadium',1.3,.5,.04,'darkmetal',0,0,z0);k.slab('stadium',.9,.26,.36,'darkwood',0,.04,z0,{bevel:.05});k.slab('stadium',1.85,.72,.07,'wood',0,.4,z0,{bevel:.03});k.act(k.band('stadium',1.87,.74,.014,'rune',0,.43,z0,.012));
  for(const s of[-1,1])cradle(k,s*.6,.6,z0,.12);k.log(1.6,.11,0,.6,z0);
  k.tor(.34,.03,'wood',.15,.47,z0,PI).rotation.y=PI/2;k.tor(.35,.012,'brass',.15,.47,z0,PI).rotation.y=PI/2;k.sph(.05,'brass',.15,.79,z0);k.act(k.cyl(.007,.007,.08,'fire',.15,.71,z0));k.sprite('glow',k.col('fire'),.15,.72,z0,.22,.22,{flicker:.4});k.emit({type:'spark',color:k.col('fire'),x:.15,y:.71,z:z0,n:12,life:.6,vel:[0,.5,0],spread:.04,drift:.9,g:2.2,size:[.035,.015]});
  k.prop('pad',-.62,.47,z0+.2,.12);k.sprite('holo|CUT 0.84',k.col('rune'),-.7,.66,z0-.2,.22,.16,{normal:true});k.prop('signH',.85,0,z0+.32,.12);k.prop('cloud',-.95,0,.15,.2);k.prop('cloud',.95,0,-.85,.2);
  dustPile(k,.15,z0+.42,.16);sawGoods(k,n,W,D,.62);return;}
 const {r,dx,cxb,Lb,Dd,zc}=sawBase(n,W);hover(k,n===5?'circle':'stadium',Lb,Dd,cxb,zc);
 const bw=Lb-.3,np=n===5?3:2;for(let i=0;i<np;i++){const px=cxb-bw/2+.25+i*(bw-.5)/(np-1);k.slab('stadium',.22,.3,.26,'darkwood',px,.1,zc,{bevel:.05});}
 k.slab('stadium',bw,.5,.06,'wood',cxb,.36,zc,{bevel:.025});k.act(k.band('stadium',bw+.02,.52,.012,'rune',cxb,.385,zc,.012));
 const sx=cxb+bw*.05,rr0=[0,0,0,.3,.34,.36][n],ry=.54;
 k.log(sx-(cxb-bw/2)-.08,.12,(cxb-bw/2+sx)/2-.02,.54,zc);for(const s of[-1,1])k.box(cxb+bw/2-sx-.15,.1,.09,'plank',(sx+cxb+bw/2)/2,.42,zc+s*.05);
 for(const s of[-1,1]){k.slab('stadium',.1,.14,ry-.1,'darkwood',sx,.1,zc+s*(rr0+.09),{bevel:.03});k.sph(.05,'brass',sx,ry,zc+s*(rr0+.06));}
 const ring=(rad,sp,slot)=>{const g=k.grp(sx,ry,zc);k.into(g,()=>{k.tor(rad,.035,slot,0,0,0,TAU,40).rotation.y=PI/2;k.act(k.tor(rad-.045,.012,'fire',0,0,0,TAU,40)).rotation.y=PI/2;for(let i=0;i<6;i++){const a=i*TAU/6;k.sph(.022,'brass',0,Math.cos(a)*rad,Math.sin(a)*rad);}});k.spin(g,'x',sp);};
 ring(rr0,3,'wood');if(n>=4)ring(rr0*.72,-4.5,'copper');if(n===5)ring(rr0*.48,6,'wood');
 k.sprite('glow',k.col('fire'),sx,ry,zc+.05,.5,.5,{flicker:.3,opacity:.8});k.emit({type:'spark',color:k.col('fire'),x:sx,y:ry,z:zc,n:16,life:.7,vel:[0,.4,.2],spread:.1,drift:.9,g:1.8,size:[.035,.015]});
 driveWheel(k,dx,zc,r);k.tube([[dx-r*.6,.18,zc+.2],[(sx+dx)/2,.16,zc+.3],[sx,.16,zc+rr0+.12]],.025,'copper',30);
 k.prop('signH',cxb-Lb/2+.3,.1,zc+Dd/2-.14,.13);k.sprite('holo|CUT 0.84',k.col('rune'),sx-.45,.7,zc+.25,.24,.18,{normal:true});
 for(const s of[-1,1])k.prop('lampA',cxb+s*(Lb/2-(n===5?.45:.15)),.1,zc-Dd/2+(n===5?.4:.18),.18,{glow:'#8ff6ff'});
 if(n===5){k.slab('circle',.6,.45,.05,'darkmetal',cxb-.9,.1,zc-.45);k.sph(.22,'glass',cxb-.9,.15,zc-.45,{tl:PI/2});k.sprite('mol',k.col('rune'),cxb-.9,.27,zc-.45,.2,.2,{normal:true});k.prop('pad',cxb-.45,.1,zc-.55,.14);}
 dress(k,Lb,Dd,cxb,zc,n,W,D);sawGoods(k,n,W,D,n===5?.95:.62);}
function sawKaijin(k,n,W,D){
 if(n===1){sawS1(k);k.prop('kelp',-.9,0,.32,.45);k.prop('coral',-.85,0,-.38,.2);k.prop('shell',.3,0,.38,.07);return;}
 if(n===2){const z0=-.3;k.slab('trap',1.8,.72,.05,'darkwood',0,.45,z0,{bevel:.012});k.slab('trap',1.86,.78,.016,'brass',0,.435,z0);
  for(const [x,z] of [[-.82,.3],[.82,.3],[-.5,-.3],[.5,-.3]]){const l=k.box(.06,.45,.06,'wood',x,0,z0+z);l.rotation.z=x*.06;}
  k.log(1.55,.11,0,.61,z0);k.box(.004,.06,.2,'soot',.15,.67,z0);handSaw(k,.15,.61,z0,.11);dustPile(k,.15,z0+.42,.18);sawdust(k,.15,.55,z0+.12);
  for(const s of[-1,1]){k.box(.05,.86,.05,'wood',s*.9,0,-.75);k.box(.06,.04,.06,'darkwood',s*.9,.86,-.75);k.box(.2,.03,.03,'darkwood',s*.82,.8,-.75);k.prop('lampK',s*.76,.79,-.75,.2,{hang:1,glow:'#ffb070'});k.sprite('shide','#ffffff',s*.4,.38,z0+.37,.05,.12,{normal:true,active:false});}
  k.prop('kelp',-.95,0,.15,.45);k.prop('coral',.95,0,-.95,.2);sawGoods(k,n,W,D,.62);return;}
 const {r,dx,pe,cxb,Lb,Dd,zc,L}=sawBase(n,W);const top=dais(k,Lb,Dd,cxb,zc,n===5?3:2);const bx0=-L/2+.2,bx1=pe-.15,sx=bx0+(bx1-bx0)*.5,ry=.44;
 for(const s of[-1,1]){k.box(bx1-bx0,.05,.07,'darkwood',(bx0+bx1)/2,ry,zc+s*.17);for(let xx=bx0+.05;xx<=bx1;xx+=.55)k.box(.07,ry-top,.07,'wood',xx,top,zc+s*.17);for(const e of[bx0,bx1])k.box(.08,.03,.08,'brass',e,ry+.05,zc+s*.17);}
 const cy=driveWheel(k,dx,zc,r);
 if(n<=4){const pz=.32,ph=.9;for(const s of[-1,1])k.box(.075,ph-.02-top,.075,'wood',sx,top,zc+s*pz);k.box(.1,.05,pz*2+.36,'darkwood',sx,ph-.02,zc);k.box(.07,.04,pz*2+.16,'wood',sx,ph-.16,zc);k.box(.04,.1,.04,'darkwood',sx,ph-.12,zc);
  k.log((bx1-bx0)*.8,.12,(bx0+bx1)/2,ry+.17,zc);
  if(n===3){k.box(.07,.52,.006,'metal',sx,.2,zc);k.box(.03,.03,.26,'darkwood',sx,.18,zc);k.rod(.006,.03,'rope',sx,.73,zc,'y');}
  else{k.box(.03,.03,.5,'metal',sx,.7,zc);k.box(.03,.03,.5,'metal',sx,.24,zc);for(let j=-2;j<=2;j++)k.box(.05,.46,.004,'metal',sx,.26,zc+j*.075);}
  lineShaft(k,sx-.15,pe-.02,zc,.24,[sx]);k.beam([pe-.07,.24,zc+.12],[dx,cy,zc+.12],.025,'rope');
  for(const s of[-1,1])k.sprite('shide','#ffffff',sx+.05,ph-.3,zc+s*pz*.55,.05,.12,{normal:true,active:false});sawdust(k,sx,ry+.06,zc+.12);}
 else{const g=k.grp(sx,.46,zc);k.into(g,()=>bladeDisc(k,.3));k.spin(g,'z',-8);k.tor(.31,.016,'brass',sx,.46,zc,PI);
  k.log(sx-.05-bx0,.12,(bx0+sx-.05)/2,ry+.17,zc);for(const s of[-1,1])k.box(bx1-sx-.1,.1,.09,'plank',(sx+bx1)/2+.05,ry+.06,zc+s*.05);
  lineShaft(k,bx0+.3,pe-.02,zc,.22,[sx]);k.box(.03,.24,.012,'rope',sx,.22,zc+.07);k.beam([pe-.07,.22,zc+.12],[dx,cy,zc+.12],.025,'rope');
  for(const ax of[-1,1])for(const az of[-1,1])k.box(.06,.8-top,.06,'wood',sx+ax*.45,top,zc+az*.38);roof(k,1.15,.95,sx,.8,zc);
  for(const ax of[-1,1])k.prop('lampK',sx+ax*.5,.8,zc+.44,.17,{hang:1,glow:'#ffb070'});sawdust(k,sx+.05,.5,zc+.14);}
 k.prop('signM',cxb-Lb*.3,0,zc+Dd/2+.05,.16);dress(k,Lb,Dd,cxb,zc,n,W,D);sawGoods(k,n,W,D,n===5?.95:.62);}

/* ======================= KILN: one kiln per placement ======================= */
const KD=[null,[.8,.75,.56],[1.1,1.0,.66],[1.95,1.1,.74],[2.7,1.15,.82],[3.0,1.6,.88]];
function potProps(k,x,z){k.prop('pot',x-.08,0,z+.03,.2,{c:'#3f6f8f'});k.prop('pot',x+.09,0,z+.06,.16,{c:'#b8863a'});k.prop('pot',x,0,z-.07,.24,{c:'#a7663f'});}
function kilnGoods(k,n){(n===1?['bricks','clay','coal']:{2:['clay','bricks','pots','coal'],3:['clay','bricks','bricks','pots','coal'],4:['clay','clay','bricks','bricks','pots','pots','coal'],5:['clay','clay','bricks','bricks','bricks','pots','pots','coal']}[n]).forEach(t=>k.defer(t));}
function kilnPos(n,W,D,bd){return {kx:n>=3?-.35:n===1?-.45:0,kz:D===1?0:-D/2+bd/2+.1};}
function fireMouth(k,x,fz,y=0){k.box(.22,.2,.06,'soot',x,y+.02,fz);k.act(k.box(.17,.13,.02,'fire',x,y+.04,fz+.025));k.tor(.12,.022,'darkstone',x,y+.15,fz+.02,PI);for(const s of[-1,1]){const d=k.box(.1,.14,.015,'brass',x+s*.18,y+.03,fz+.05);d.rotation.y=-s*.7;}for(const s of[-1,1])k.sprite('flame',k.col('fire'),x+s*.04,y+.11,fz+.07,.08,.16,{flicker:1});k.sprite('glow',k.col('fire'),x,y+.12,fz+.1,.45,.45,{opacity:.65,flicker:.3});}
function kilnDwarves(k,n,W,D){const [bw,bd,H]=KD[n],{kx,kz}=kilnPos(n,W,D,bd);
 const b1=H*.34,b2=H*.26,b3=H*.15;k.slab('oct',bw,bd,b1,'brick',kx,0,kz,{bevel:.015});k.slab('oct',bw-.14,bd-.14,b2,'brick',kx,b1,kz,{bevel:.015});
 let yt=b1+b2;if(n<=2){const rb=(Math.min(bw,bd)-.14)/2;k.cyl(rb*.38,rb,b3+.06,'brick',kx,yt,kz,8);yt+=b3+.06;}else{k.slab('oct',bw-.34,bd-.34,b3,'brick',kx,yt,kz,{bevel:.015});yt+=b3;}
 for(const [ww,dd,y] of [[bw,bd,b1],[bw-.14,bd-.14,b1+b2]]){k.band('oct',ww+.012,dd+.012,.03,'darkstone',kx,y-.045,kz,.012);k.act(k.band('oct',ww+.018,dd+.018,.012,'rune',kx,y-.036,kz,.012));}
 const cr=.06+n*.014;(n>=4?[-bw*.22,bw*.22]:[0]).forEach(o=>{k.cyl(cr*.8,cr,H-yt+.02,'brick',kx+o,yt-.02,kz,8);k.cyl(cr*.95,cr*.95,.03,'soot',kx+o,H-.02,kz,8);k.emit({type:'smoke',color:'#8d8781',normal:true,x:kx+o,y:H,z:kz,n:10,life:3,vel:[.02,.18,.01],spread:.05,drift:.08,size:[.12,.45],opacity:.55});});
 const m=[0,1,1,2,3,4][n],fz=kz+bd/2-.02,sp=m>1?Math.min(.6,(bw-.3)/(m-1)):0;for(let i=0;i<m;i++)fireMouth(k,kx+(i-(m-1)/2)*sp,fz);k.light(kx,.25,fz+.35,k.col('fire'),1.6,2.8);
 if(n>=2)for(let j=0;j<3;j++)k.sprite('rune'+j,k.col('rune'),kx+(j-1)*bw*.28,b1+b2*.5,kz+bd/2-.04,.07,.07,{opacity:.9});
 if(n>=3)blower(k,kx+bw/2+.38,kz,kx+bw/2);
 if(n>=2){const px=kx-bw/2-.07,pz=kz+bd/2-.12;k.box(.05,.82,.05,'darkwood',px,0,pz);k.box(.05,.04,.3,'darkwood',px,.8,pz-.13);k.prop('peel',px,.8,pz-.04,.5,{hang:1});k.prop('tongs',px,.8,pz-.22,.34,{hang:1});}
 dress(k,bw,bd,kx,kz,n,W,D);kilnGoods(k,n,W,D,(kz+bd/2+D/2)/2);}
function kilnAliens(k,n,W,D){const [bw,bd,H]=KD[n],{kx,kz}=kilnPos(n,W,D,bd),t=n<=2?'circle':'stadium';
 k.slab(t,bw+.1,bd+.1,.05,'darkmetal',kx,0,kz);k.act(k.band(t,bw+.13,bd+.13,.014,'rune',kx,.04,kz,.014));
 const bh=H*.5;k.slab(t,bw,bd,bh,'brick',kx,.05,kz,{bevel:.06});k.band(t,bw+.02,bd+.02,.035,'brass',kx,.05+bh-.07,kz,.02);
 const ch=H*.38;k.slab(t,bw-.06,bd-.06,ch,'brick',kx,.05+bh-.03,kz,{bevel:Math.min(ch/2.3,(bd-.06)/4)});const yt=.02+bh+ch;
 const m=[0,1,1,2,3,4][n],fz=kz+bd/2,py=.05+bh*.45,sp=m>1?Math.min(.55,(bw-.4)/(m-1)):0;
 for(let i=0;i<m;i++){const x=kx+(i-(m-1)/2)*sp;k.cyl(.085,.085,.02,'darkmetal',x,py-.01,fz).rotation.x=PI/2;k.act(k.cyl(.07,.07,.012,'fire',x,py-.006,fz+.012)).rotation.x=PI/2;k.tor(.085,.016,'brass',x,py,fz+.012);k.sprite('glow',k.col('fire'),x,py,fz+.08,.38,.38,{flicker:.3,opacity:.8});}
 (n>=4?[-bw*.25,bw*.25]:[bw*.15]).forEach(o=>{const vx=kx+o;k.cyl(.04,.045,H-yt+.1,'darkmetal',vx,yt-.1,kz,12);k.cyl(.05,.05,.02,'brass',vx,H-.02,kz,12);k.emit({type:'smoke',color:'#eef6ff',normal:true,x:vx,y:H,z:kz,n:10,life:2.2,vel:[.01,.25,.01],spread:.04,drift:.06,size:[.1,.4],opacity:.5});});
 if(t==='stadium'){const by=kz-bd/2-.03;k.tube([[kx-bw/2+.15,.06,by+.03],[kx-bw/2+.2,.32,by],[kx+bw/2-.2,.32,by],[kx+bw/2-.15,.06,by+.03]],.022,'copper',40);}
 for(let i=0;i<Math.max(1,m-1);i++)k.sprite('holo|'+(1300+i*35)+'°',k.col('rune'),kx-bw/2+.3+i*.75,yt*.72,fz+.14,.24,.18,{opacity:.95,normal:true});
 if(t==='stadium')k.prop('lampA',kx,yt-.03,kz,.14,{glow:'#8ff6ff'});k.prop('signH',kx+bw/2-.12,.05,fz+.05,.12);k.light(kx,py,fz+.35,k.col('fire'),1.4,2.6);
 if(n>=3){blower(k,kx+bw/2+.38,kz,kx+bw/2);k.prop('pad',kx+bw/2+.38,.5,kz+.25,.12);}
 dress(k,bw,bd,kx,kz,n,W,D);kilnGoods(k,n,W,D,(kz+bd/2+D/2)/2);}
const KK=[null,[.9,.32,.05],[1.35,.38,.08],[1.75,.4,.1],[2.4,.44,.13],[2.75,.5,.15]];
function kilnKaijin(k,n,W,D){const [L,r,rise]=KK[n],H=KD[n][2],kx=n===1?-.1:-W/2+.42+L/2,kz=D===1?0:-D/2+r+.2;
 const top=dais(k,L+.2,2*r+.24,kx,kz,n>=4?2:1);const hv=Math.min(r,H-top-rise-.04),ang=Math.atan2(rise,L);const G=k.grp(kx,top+rise/2,kz);G.rotation.z=ang;
 k.into(G,()=>{k.box(L,.06,2*r+.04,'stone',0,-.06,0);const v=k.mesh(cylGeo(r,r,L,22,k.den('brick'),false,0,PI),'brick',0,0,0);v.rotation.z=PI/2;v.scale.x=hv/r;
  const nr=Math.max(2,Math.round(L/.42)+1);for(let i=0;i<nr;i++){const t=k.tor(r*1.02,.02,'darkstone',-L/2+i*L/(nr-1),0,0,PI);t.rotation.y=PI/2;t.scale.y=hv/r;}
  const m=[0,1,1,2,3,4][n];for(let i=0;i<m;i++){const px=-L/2+(i+.5)*L/m+.05,py=hv*.45,pz=r*.89;k.tor(.05,.013,'darkmetal',px,py,pz);k.act(k.cyl(.04,.04,.006,'fire',px,py-.003,pz)).rotation.x=PI/2;k.sprite('glow',k.col('fire'),px,py,pz+.06,.2,.2,{opacity:.7,flicker:.3});}});
 const x0=kx-L/2,xr=kx+L/2;k.box(.07,.2,.26,'soot',x0-.02,top,kz);k.act(k.box(.02,.13,.2,'fire',x0-.05,top+.02,kz));for(const s of[-1,1])k.sprite('flame',k.col('fire'),x0-.09,top+.1,kz+s*.05,.08,.16,{flicker:1});k.sprite('glow',k.col('fire'),x0-.13,top+.1,kz,.45,.45,{opacity:.7,flicker:.3});k.light(x0-.3,.25,kz+.1,k.col('fire'),1.5,2.6);
 for(const s of[-1,1])k.box(.045,.62,.045,'wood',x0-.32,0,kz+s*.26);roof(k,.44,.66,x0-.16,.62,kz);k.tube([[x0-.32,.56,kz-.26],[x0-.3,.5,kz],[x0-.32,.56,kz+.26]],.02,'rope',16);
 for(const s of[-1,0,1])k.sprite('shide','#ffffff',x0-.31,.45+(s?.04:0),kz+s*.13,.05,.12,{normal:true,active:false});k.prop('lampK',x0-.32,.62,kz+.36,.16,{hang:1,glow:'#ffb070'});
 k.cyl(.1,.12,H-top,'brick',xr-.02,top,kz,5);k.cyl(.13,.13,.03,'darkstone',xr-.02,H-.03,kz,5);k.emit({type:'bubble',color:'#dff6ff',normal:true,x:xr-.02,y:H+.02,z:kz,n:12,life:2.6,vel:[0,.22,0],spread:.08,drift:.12,size:[.035,.07],opacity:.9});
 if(n>=3)blower(k,W/2-.43,kz,xr+.1);k.prop('signM',kx,0,kz+r+.18,.14);dress(k,L+.4,2*r+.24,kx-.1,kz,n,W,D);kilnGoods(k,n,W,D,(kz+r+.12+D/2)/2);}

/* ======================= ALEMBIC: one apparatus per placement ======================= */
function alGoods(k,n){if(n===1)return;({2:['basket','crate','rack'],3:['basket','basket','crate','rack'],4:['basket','basket','crate','rack','rack'],5:['basket','basket','crate','crate','rack','rack']}[n]).forEach(t=>k.defer(t));}
function shelf(k,x,y,z,w,fr,items){for(const s of[-1,1])k.box(.04,.82-y,.14,fr,x+s*w/2,y,z);for(const yy of[y+.22,y+.48])k.box(w,.025,.14,fr,x,yy,z);k.box(w+.06,.025,.16,fr,x,.8,z);
 const nn=Math.max(2,Math.floor(w/.11));[y+.245,y+.505].forEach((yy,row)=>{for(let i=0;i<nn;i++){const it=items[(i+row*2)%items.length];k.prop(it[0],x-w/2+.07+i*(w-.14)/(nn-1),yy,z,it[1],{c:it[2]});}});}
function stillD(k,x,y,z,s){k.slab('oct',.5*s,.45*s,.2*s,'brick',x,y,z,{bevel:.01});k.box(.16*s,.11*s,.03,'soot',x,y+.02,z+.225*s);k.act(k.box(.12*s,.08*s,.01,'fire',x,y+.03,z+.225*s+.016));
 k.sprite('glow',k.col('fire'),x,y+.08*s,z+.25*s+.05,.32*s,.32*s,{opacity:.7,flicker:.4});k.sprite('flame',k.col('fire'),x,y+.07*s,z+.24*s+.03,.06*s,.12*s,{flicker:1});
 const y1=y+.2*s;k.mesh(new THREE.LatheGeometry([[0,0],[.16,0],[.21,.06],[.23,.14],[.2,.24],[.12,.3],[.06,.32],[.05,.36],[0,.36]].map(p=>new THREE.Vector2(p[0]*s,p[1]*s)),20),'copper',x,y1,z);
 k.tor(.226*s,.008*s,'brass',x,y1+.14*s,z).rotation.x=PI/2;const hy=y1+.41*s;k.sph(.06*s,'copper',x,hy,z,{ws:14,hs:10});k.prop('gauge',x+.16*s,y1+.12*s,z+.2*s,.08*s);k.light(x,y+.1,z+.4,k.col('fire'),1.2,2.2);return {hx:x,hy};}
function wormTub(k,x,y,z,s){const r=.16*s,h=.42*s;k.cyl(r,r*.92,h,'darkwood',x,y,z,16);for(const f of[.2,.8])k.tor(r*(1-.04*f)+.004,.008,'darkmetal',x,y+h*f,z).rotation.x=PI/2;k.cyl(r*.88,r*.88,.006,'water',x,y+h-.02,z,16);k.tor(r*.55,.012,'copper',x,y+h-.01,z).rotation.x=PI/2;
 const tx=x+r*.75,tz=z+r*.75;k.tube([[x+r*.6,y+.12*s,z+r*.6],[tx+.04,y+.12*s,tz+.04],[tx+.06,y+.1*s,tz+.06]],.01,'copper',10);k.cyl(.06,.06,.13,'glass',tx+.08,y,tz+.08,14);k.cyl(.052,.052,.07,'liquid',tx+.08,y+.004,tz+.08,14);return {top:y+h};}
const SHD=[['bottle',.13,LQ[0]],['jar',.1,LQ[3]],['bottle',.12,LQ[2]],['flask',.12,LQ[1]],['scroll',.1],['jar',.1,LQ[4]]];
function alembicDwarves(k,n,W,D){
 if(n===1){const bx=-.35,th=.45;k.slab('oct',1.1,.55,.07,'stone',bx,.38,0,{bevel:.012});for(const s of[-1,1])k.slab('oct',.2,.42,.38,'darkstone',bx+s*.38,0,0,{bevel:.01});
  k.cyl(.06,.045,.07,'copper',bx-.25,th,0,14);k.tor(.075,.006,'brass',bx-.25,th+.1,0).rotation.x=PI/2;k.sprite('flame',k.col('fire'),bx-.25,th+.11,0,.05,.1,{flicker:1});glassware(k,bx-.25,bx+.15,th+.1,th,0);
  k.prop('bottle',bx+.32,th,-.14,.13,{c:LQ[0]});k.prop('jar',bx+.42,th,.05,.1,{c:LQ[3]});k.prop('candle',bx-.45,th,-.16,.1);k.sprite('flame',k.col('fire'),bx-.45,th+.12,-.16,.03,.06,{flicker:1,active:false});k.prop('scroll',bx+.05,th,-.18,.08);
  k.defer('basket');k.defer('crate');dress(k,1.1,.55,bx,0,1,W,D);return;}
 if(n===2){const z0=-.35;k.slab('oct',1.7,.62,.08,'stone',0,.4,z0,{bevel:.015});for(const s of[-1,1])k.slab('oct',.26,.5,.4,'darkstone',s*.6,0,z0,{bevel:.012});
  const h=stillD(k,-.35,.48,z0,.62),rx=.3;k.cyl(.07,.07,.14,'glass',rx,.48,z0,14);k.cyl(.06,.06,.08,'liquid',rx,.485,z0,14);k.tube([[h.hx+.04,h.hy,z0],[h.hx+.2,h.hy+.02,z0],[rx-.02,.68,z0],[rx,.62,z0]],.012,'copper',24);
  for(let j=0;j<3;j++)k.prop(j===1?'jar':'bottle',.5+j*.1,.48,z0-.14,j===1?.1:.13,{c:LQ[j+1]});
  for(const s of[-1,1])k.box(.06,.86,.06,'darkwood',s*.85,0,-.88);k.box(1.76,.05,.05,'darkwood',0,.81,-.88);for(let j=0;j<6;j++)k.prop('herbs',-.6+j*.24,.8,-.86,.22,{hang:1});k.prop('lampD',.75,.8,-.84,.18,{hang:1,glow:'#ffa040'});
  dress(k,1.7,.62,0,z0,2,W,D);alGoods(k,n,W,D,.6);return;}
 const Lp=[0,0,0,2.4,3.3,3.5][n],Dd=n===5?1.65:1.05,zc=n===5?-.6:-.4,top=plinth(k,Lp,Dd,0,zc,n===5?3:2),s=[0,0,0,1,1.05,1.1][n];
 const sx=-Lp*.26,tx=Lp*.26,h=stillD(k,sx,top,zc+.08,s),wt=wormTub(k,tx,top,zc,s);
 if(n>=4){const cx=(sx+tx)/2+.05;k.cyl(.07,.07,.6,'copper',cx,top,zc,16);for(const yy of[.2,.4,.6])k.tor(.074,.01,'brass',cx,top+yy,zc).rotation.x=PI/2;k.box(.03,.12,.01,'glass',cx,top+.3,zc+.072);k.act(k.box(.022,.09,.006,'aether',cx,top+.31,zc+.071));k.sprite('glow',k.col('aether'),cx,top+.36,zc+.1,.22,.22,{opacity:.6});
  const g=k.grp(cx,top+.64,zc);k.into(g,()=>{for(let i=0;i<3;i++)k.box(.16,.008,.03,'brass',0,0,0).rotation.y=i*PI/3;k.sprite('rune3',k.col('rune'),0,.05,0,.06,.06);});k.spin(g,'y',3);
  k.tube([[h.hx+.05,h.hy,zc+.08],[h.hx+.25,h.hy+.04,zc+.05],[cx-.05,top+.62,zc],[cx,top+.6,zc]],.016*s,'copper',24);k.tube([[cx+.06,top+.45,zc],[cx+.25,top+.48,zc],[tx-.06,wt.top+.05,zc],[tx,wt.top,zc]],.014,'copper',24);}
 else{k.tube([[h.hx+.05,h.hy,zc+.08],[h.hx+.3,h.hy+.04,zc+.05],[(sx+tx)/2,h.hy-.05,zc],[tx-.06,wt.top+.06,zc],[tx,wt.top,zc]],.016,'copper',30);const g=k.grp(tx,wt.top+.03,zc);k.into(g,()=>{for(let i=0;i<2;i++)k.box(.22,.01,.025,'brass',0,0,0).rotation.y=i*PI/2;});k.spin(g,'y',2);}
 shelf(k,0,top,zc-Dd/2+.2,Lp*.55,'darkwood',SHD);for(let j=0;j<5;j++)k.prop('herbs',-Lp*.24+j*Lp*.12,.8,zc-Dd/2+.28,.2,{hang:1});
 for(const s2 of[-1,1]){k.prop('candle',s2*(Lp/2-.3),top,zc+Dd/2-.28,.1);k.sprite('flame',k.col('fire'),s2*(Lp/2-.3),top+.12,zc+Dd/2-.28,.03,.06,{flicker:1});}
 if(n===5){k.act(k.band('circle',1.1,.9,.012,'rune',sx,top,zc+.08,.02));for(let j=0;j<6;j++){const a=j*TAU/6;k.sprite('rune'+(j%4),k.col('rune'),sx+Math.cos(a)*.55,top+.06,zc+.08+Math.sin(a)*.45,.07,.07);}}
 k.prop('signR',0,0,zc+Dd/2+.04,.18);dress(k,Lp,Dd,0,zc,n,W,D);alGoods(k,n,W,D,(zc+Dd/2+D/2)/2);}
function reactor(k,x,y,z,cr,h){k.cyl(cr*1.25,cr*1.3,.06,'darkmetal',x,y,z,24);k.act(k.tor(cr*1.05,.012,'fire',x,y+.07,z,TAU,32)).rotation.x=PI/2;k.cyl(cr,cr,h,'glass',x,y+.06,z,24);k.cyl(cr*.85,cr*.85,h*.7,'liquid',x,y+.07,z,24);k.cyl(cr*1.1,cr*1.15,.05,'darkmetal',x,y+.06+h,z,24);k.tor(cr*1.12,.012,'brass',x,y+.085+h,z).rotation.x=PI/2;
 k.emit({type:'bubble',color:k.col('liquid'),x,y:y+.1,z,n:10,life:1.4,vel:[0,h*.45,0],spread:cr*1.2,drift:.02,size:[.02,.035],opacity:.9});k.sprite('glow',k.col('liquid'),x,y+.06+h*.4,z,cr*5,cr*5,{opacity:.4,flicker:.15});k.light(x,y+h*.5,z+.3,k.col('liquid'),.9,2);return y+.11+h;}
function alembicAliens(k,n,W,D){
 if(n===1){const x=-.4;k.slab('circle',.4,.4,.04,'darkmetal',x,0,0);k.slab('circle',.16,.16,.36,'darkwood',x,.04,0,{bevel:.03});k.slab('circle',.75,.6,.06,'wood',x,.4,0,{bevel:.025});k.act(k.band('circle',.77,.62,.012,'rune',x,.43,0,.012));
  reactor(k,x-.08,.46,0,.07,.25);k.prop('flask',x+.18,.46,.06,.12,{c:LQ[1]});k.prop('vial',x+.26,.46,-.12,.1,{c:LQ[4]});k.prop('vial',x-.28,.46,.12,.1,{c:LQ[2]});k.sprite('mol',k.col('rune'),x+.12,.82,0,.14,.14,{normal:true});
  k.defer('crate');k.defer('basket');k.prop('cloud',.95,0,-.4,.18);k.prop('cloud',-.9,0,.4,.2);return;}
 if(n===2){const z0=-.35;k.slab('circle',.6,.45,.04,'darkmetal',0,0,z0);k.slab('circle',.22,.2,.36,'darkwood',0,.04,z0,{bevel:.04});k.slab('circle',1.5,.8,.07,'wood',0,.4,z0,{bevel:.03});k.act(k.band('circle',1.52,.82,.012,'rune',0,.435,z0,.012));
  const t=reactor(k,0,.47,z0,.1,.26);for(const s of[-1,1]){const fx=s*.45;k.tube([[0,t-.02,z0],[s*.2,t+.02,z0],[fx,.62,z0+.05],[fx,.57,z0+.05]],.012,'copper',24);k.prop('flask',fx,.47,z0+.05,.13,{c:LQ[s>0?1:4]});}
  [[-.28,.22,LQ[0]],[.3,.24,LQ[2]],[-.55,-.12,LQ[3]]].forEach(([x,zz,c])=>k.prop('vial',x,.47,z0+zz,.1,{c}));k.prop('pad',.55,.47,z0-.15,.11);k.sprite('mol',k.col('rune'),.22,.78,z0-.1,.14,.14,{normal:true});
  k.prop('cloud',-.95,0,.05,.2);k.prop('cloud',.95,0,-.8,.18);alGoods(k,n,W,D,.6);return;}
 const rw=[0,0,0,2.2,2.9,3.2][n],rd=n===5?1.6:1.05,zc=n===5?-.6:-.4,hw=n===5?.48:.34;hover(k,'circle',rw+.1,rd+.1,0,zc);
 const ex=rw/2-hw/2,ez=rd/2-hw*.45,P=a=>[Math.cos(a)*ex,zc+Math.sin(a)*ez];
 for(let i=0;i<6;i++){const [px,pz]=P(i*TAU/6+.5);k.slab('circle',.12,.12,.32,'darkwood',px,.1,pz,{bevel:.03});}
 k.slab('circle',rw,rd,.06,'wood',0,.42,zc,{hole:[rw-2*hw,rd-1.8*hw]});k.act(k.band('circle',rw+.02,rd+.02,.012,'rune',0,.45,zc,.012));
 const cr=[0,0,0,.16,.19,.22][n],t=reactor(k,0,.1,zc,cr,.62),nt=[0,0,0,4,5,6][n];
 for(let i=0;i<nt;i++){const a=i*TAU/nt+.3,[mx,mz]=P(a);k.tube([[0,t-.03,zc],[Math.cos(a)*cr*2,t+.03,zc+Math.sin(a)*cr*1.5],[mx,.66,mz],[mx,.6,mz]],.012,'copper',24);k.prop('flask',mx,.48,mz,.13,{c:LQ[i%5]});
  for(const o of[-.22,.22]){const [vx,vz]=P(a+o);k.prop('vial',vx,.48,vz,.1,{c:LQ[(i+2)%5]});}}
 {const [qx,qz]=P(PI*.5+TAU/nt/2);k.cyl(.09,.1,.06,'darkmetal',qx,.48,qz,16);k.sph(.085,'glass',qx,.54,qz,{tl:PI/2});const g=k.grp(qx,.56,qz);k.into(g,()=>{for(let i=0;i<2;i++)k.box(.14,.01,.02,'copper',0,0,0).rotation.y=i*PI/2;for(let i=0;i<4;i++)k.cyl(.012,.012,.04,'liquid',Math.cos(i*PI/2)*.06,-.02,Math.sin(i*PI/2)*.06,6);});k.spin(g,'y',12);}
 const og=k.grp(0,.88,zc);k.into(og,()=>{for(let i=0;i<3;i++){const a=i*TAU/3;k.sprite('mol',k.col('rune'),Math.cos(a)*cr*2.6,0,Math.sin(a)*cr*2.6,.13,.13,{normal:true});}});k.spin(og,'y',.8);
 {const [ax,az]=P(PI*.5-TAU/nt/2);k.prop('pad',ax,.48,az,.12);}k.sprite('holo|SYN 72%',k.col('rune'),-rw/2+.35,.7,zc+.2,.24,.18,{normal:true});k.prop('signH',rw/2-.15,.1,zc+rd/2-.05,.12);
 for(const s of[-1,1])k.prop('lampA',s*(rw/2-.05),.1,zc,.18,{glow:'#8ff6ff'});dress(k,rw,rd,0,zc,n,W,D);alGoods(k,n,W,D,(zc+rd/2+D/2)/2);}
function ranbiki(k,x,y,z,s){k.box(.2*s,.1*s,.2*s,'darkstone',x,y,z);for(let j=0;j<5;j++)k.act(k.sph(.022*s,'ember',x+(hash(j+x)-.5)*.1*s,y+.1*s,z+(hash(j*2.7+z)-.5)*.1*s,{ws:8,hs:6}));k.sprite('glow',k.col('fire'),x,y+.1*s,z+.12*s,.3*s,.3*s,{opacity:.6,flicker:.4});
 const y1=y+.1*s;k.cyl(.075*s,.065*s,.11*s,'metal',x,y1,z,18);const y2=y1+.11*s;k.cyl(.07*s,.078*s,.1*s,'shell',x,y2,z,18);k.tor(.078*s,.006*s,'brass',x,y2,z).rotation.x=PI/2;const y3=y2+.1*s;k.cyl(.1*s,.06*s,.055*s,'pearl',x,y3,z,18);k.cyl(.09*s,.09*s,.004,'water',x,y3+.05*s,z,18);
 k.sprite('glow',k.col('aether'),x,y3+.12*s,z,.22*s,.22*s,{opacity:.6,flicker:.2});k.light(x,y+.2,z+.3,k.col('fire'),1,2);return {sy:y2+.05*s,top:y3+.055*s};}
function shellCup(k,x,y,z,s=1){k.dbl(sphGeo(.065*s,16,8,PI/2,PI/2,1),'shell',x,y+.052*s,z).scale.y=.8;k.cyl(.055*s,.055*s,.004,'liquid',x,y+.03*s,z,14);}
function spout(k,x,sy,s,cx,cy,cz,z){k.tube([[x,sy,z],[(x+cx)/2,sy-.01,(z+cz)/2],[cx,cy+.07,cz],[cx,cy+.05,cz]],.01,'metal',16);}
function alembicKaijin(k,n,W,D){
 if(n===1){const x=-.35;k.slab('trap',1.1,.55,.04,'darkwood',x,.28,0,{bevel:.01});k.slab('trap',1.14,.59,.014,'brass',x,.27,0);for(const [lx,lz] of [[-.48,.22],[.48,.22],[-.28,-.22],[.28,-.22]])k.box(.05,.28,.05,'wood',x+lx,0,lz);
  const R=ranbiki(k,x-.2,.32,0,1);spout(k,x-.2+.07,R.sy,1,x+.2,.32,0,0);shellCup(k,x+.2,.32,0);k.prop('sake',x+.38,.32,-.12,.12);k.prop('sake',x+.3,.32,.14,.1);k.prop('ofuda',x+.05,.32,-.18,.1);
  k.defer('basket');k.defer('crate');k.prop('kelp',-.95,0,.35,.42);k.prop('coral',.95,0,-.4,.2);return;}
 if(n===2){const z0=-.35;k.slab('pent',1.5,.85,.05,'darkwood',0,.3,z0,{bevel:.012});k.slab('pent',1.56,.91,.016,'brass',0,.29,z0);fitPts('pent',1.3,.72).forEach(([lx,ly])=>k.box(.05,.3,.05,'wood',lx,0,z0-ly));
  const R=ranbiki(k,-.15,.35,z0,1.3);for(const [cx,cz] of [[.35,z0+.15],[.4,z0-.12]]){spout(k,-.15+.08,R.sy,1.3,cx,.35,cz,z0);shellCup(k,cx,.35,cz,1.1);}
  k.prop('sake',-.55,.35,z0+.1,.12);k.prop('jar',-.5,.35,z0-.15,.1,{c:'#f2ede3'});k.box(.05,.88,.05,'wood',-.85,0,-.85);k.box(.2,.03,.03,'darkwood',-.77,.84,-.85);k.prop('lampK',-.7,.83,-.85,.2,{hang:1,glow:'#ffb070'});
  k.tube([[-.15,.82,-.85],[-.15,.84,z0-.25],[-.15,R.top+.06,z0-.04]],.015,'bamboo',16);k.box(.05,.84,.05,'wood',-.15,0,-.86);
  k.prop('kelp',.95,0,-.6,.45);k.prop('coral',-.95,0,.05,.2);k.prop('shell',.3,0,.05,.07);alGoods(k,n,W,D,.6);return;}
 const Lp=[0,0,0,2.3,3.2,3.4][n],Dd=n===5?1.65:1.05,zc=n===5?-.6:-.4,top=dais(k,Lp,Dd,0,zc,n===5?3:2),s=[0,0,0,1.5,1.75,2.0][n],sx=n>=4?-Lp*.12:0;
 const R=ranbiki(k,sx,top,zc,s),nc=[0,0,0,2,3,4][n];for(let i=0;i<nc;i++){const a=.35+i*(PI-.7)/Math.max(1,nc-1),rc=.3*s,cx=sx+Math.cos(a)*rc,cz=zc+Math.sin(a)*rc*.75;spout(k,sx+Math.cos(a)*.08*s,R.sy,s,cx,top,cz,zc+Math.sin(a)*.06*s);shellCup(k,cx,top,cz,1.2);}
 const pz=zc-Dd/2+.2;k.box(.06,.9-top,.06,'wood',sx,top,pz);k.box(.08,.03,.08,'darkwood',sx,.9,pz);k.tube([[sx,.86,pz],[sx,.86,(pz+zc)/2],[sx,R.top+.04,zc-.05]],.016,'bamboo',16);
 k.emit({type:'bubble',color:'#d8f4ff',normal:true,x:sx,y:R.top+.02,z:zc-.04,n:6,life:.7,vel:[0,.12,0],spread:.06,drift:.05,size:[.02,.035],opacity:.85});
 if(n>=4){const g=k.grp(Lp*.3,top,zc);g.scale.setScalar(.88);k.into(g,()=>alembicMech(k,0,0));}
 for(let i=0;i<4;i++)k.prop(i%2?'sake':'jar',-Lp*.4+i*.11,top,zc+Dd/2-.25,.11,{c:'#f2ede3'});
 for(const s2 of[-1,1]){const lx=s2*(Lp/2-.35),lz=zc+Dd/2-.2;k.box(.05,.88-top,.05,'wood',lx,top,lz);k.box(.18,.03,.03,'darkwood',lx-s2*.07,.84,lz);k.prop('lampK',lx-s2*.13,.83,lz,.18,{hang:1,glow:'#ffb070'});k.prop('ofuda',lx,top+.3,lz+.03,.12);}
 k.prop('signM',0,0,zc+Dd/2+.05,.15);dress(k,Lp,Dd,0,zc,n,W,D);alGoods(k,n,W,D,(zc+Dd/2+D/2)/2);}

const BUILD={saw:(k,n)=>({dwarves:sawDwarves,aliens:sawAliens,kaijin:sawKaijin})[k.race](k,n,SZ[n].w,SZ[n].d),
 kiln:(k,n)=>({dwarves:kilnDwarves,aliens:kilnAliens,kaijin:kilnKaijin})[k.race](k,n,SZ[n].w,SZ[n].d),
 alembic:(k,n)=>({dwarves:alembicDwarves,aliens:alembicAliens,kaijin:alembicKaijin})[k.race](k,n,SZ[n].w,SZ[n].d)};

/* ---------- design notes ---------- */
const TROPE={dwarves:'Octagons, chamfered corners and stepped stone plinths, with a rune band that lights while the machine runs. Heavy, squared, built to last.',
 aliens:'Circles, ellipses and stadium shapes with soft rounded edges, floating on hover pads with a glowing rim. Light, clean, modular.',
 kaijin:'Pentagons and trapezoids, a black-lacquer lip on every tier, red posts, torii frames and pagoda roofs, dressed with kelp, coral and paper lanterns.'};
const DESIGN={
 saw:{id:'carpentry.saw_bench',tab:'Saw bench',recipe:'Logs → 4 Planks · Unskilled',
  neutral:'Turns logs into planks. Each placement is one saw that grows with size: a hand saw, a saw table, then a single powered saw on a raised base that gets longer, heavier and more mechanical.',
  grow:['A hand saw over trestles or a cradle, with a few planks.','A heavy saw table with the log clamped down, and planks and logs in front.','One powered saw on a raised bed, driven by a wheel at the end.','The bed grows longer, with a bigger saw on a line shaft.','The broadest base and the biggest cutter and drive, with a stocked yard.'],
  spin:'Drive wheel (size 3+), line shaft (4+), circular blade (dwarves and kaijin at 5). Aliens: ring cutters, one ring at size 3, two at 4, three at 5.',
  active:'Sawdust at the cut. Dwarves: rune band, flywheel runes. Aliens: plasma beam, ring glow, sparks, turbine core. Kaijin: water pouring onto the wheel.',
  races:{dwarves:{name:'Saw bench',look:'Heavy octagonal benches and stepped stone plinths. A bow saw at sizes 1–2, then one pit saw, one frame saw, and finally a big mill blade under an octagonal iron hood, driven by a rune-rimmed flywheel. Tools hang on rails and iron lanterns light the yard.',sizes:['Saw horse','Saw table','Pit saw','Frame saw','Mill saw']},
   aliens:{name:'Cutter rig',sug:1,look:'Stadium-shaped hover pads and tables with glowing rims. A plasma wand, then an arched laser gantry. From size 3 the log passes through one ring cutter whose spinning rings multiply with size, driven by a caged turbine.',sizes:['Cutting rig','Cutting table','Ring cutter','Twin-ring cutter','Gyro mill']},
   kaijin:{name:'Saw bench',look:'Trapezoid lacquer tables and pentagonal stone daises with black lips. A pull saw, then one torii-frame saw run by an overshot water wheel. At size 5 a single blade sits under a pagoda canopy hung with paper lanterns.',sizes:['Sawbuck','Saw table','Pit saw','Torii saw','Water-mill saw'],sug:2}}},
 kiln:{id:'kiln.kiln',tab:'Kiln',recipe:'2 Clay + Charcoal → 3 Bricks · Unskilled<br>2 Clay + Pigments + Charcoal → 2 Ceramics · Unskilled',
  neutral:'Fires clay into bricks and ceramics. Each placement is one kiln that grows longer and hungrier, with more fire mouths, more chimneys or vents, and a blower from size 3.',
  grow:['One small kiln and a single fire mouth.','A larger kiln, with stock laid out in front.','A long kiln with two mouths and a blower.','Longer still, three mouths, twin chimneys or vents.','The great kiln: four mouths, the biggest body and blower.'],
  spin:'Bellows crank (dwarves) or blower fan (aliens, kaijin), size 3+.',
  active:'Fire, flames and glow at every mouth, and a light. Dwarves: rune bands, smoke. Aliens: plasma portholes, steam, holo readouts. Kaijin: stoke-port glow, bubbles.',
  races:{dwarves:{name:'Kiln',look:'An octagonal bottle kiln in stepped brick tiers, with a rune band at each step. It stretches into a long kiln hall with up to four arched mouths behind brass doors and twin chimneys. Hand bellows from size 3; a peel and tongs hang beside it.',sizes:['Pot kiln','Beehive kiln','Long kiln','Bottle kiln','Kiln hall'],sug:2},
   aliens:{name:'Sinter pod',sug:1,look:'A ceramic-tile pod with a soft rounded top on a hover pad: round at sizes 1–2, then a long stadium capsule with a row of plasma portholes, steam vents, a coolant loop and a beacon on top.',sizes:['Kiln pod','Sinter pod','Sinter capsule','Long capsule','Sinter hull']},
   kaijin:{name:'Dragon kiln',sug:1,look:'A single climbing kiln: one coral-brick tunnel sloping uphill on a pentagonal dais, longer at every size with more stoke ports. The firebox has its own small roof, rope and paper charms; a five-sided chimney vents bubbles.',sizes:['Pit kiln','Hill kiln','Climbing kiln','Long climbing kiln','Dragon kiln']}}},
 alembic:{id:'alchemy.alembic',tab:'Alembic',recipe:'2 Herbs + Glass → Tinctures · Literate<br>Sulfur + Silver Ingot → Quicksilver · Scholar<br>Tinctures + Glimmer Dust + Quicksilver → Elixirs · Scholar',
  neutral:'Distils herbs and metals into tinctures, quicksilver and elixirs. Each placement is one apparatus: a small retort, a still on its own table, then a single big distillery on a raised base.',
  grow:['A small retort or still on a side bench.','A proper still on its own table, with stock in front.','One distillery on a raised base: the main vessel, a condenser and receivers.','A bigger vessel, plus a column or centrifuge and more receivers.','The grand apparatus: the largest vessel, full shelves, every helper running.'],
  spin:'Dwarves: stirring paddle (3), column vane (4+). Aliens: centrifuge rotor and orbiting holograms (3+). Kaijin: moon wheel (4+).',
  active:'Burner fire, bubbling brew and its glow. Dwarves: rune bands, rune circle at 5. Aliens: plasma rings, holograms. Kaijin: ember glow, moonlit cooling bowl.',
  races:{dwarves:{name:'Alembic',look:'Octagonal stone benches and plinths. A glass retort, then a hammered copper pot still on a brick firebox, with a swan neck to a worm-tub condenser. A reflux column with a spinning vane joins at size 4 and a rune circle at 5. Shelves of bottles, jars and dried herbs are sprites.',sizes:['Retort','Alembic','Pot still','Column still','Grand distillery'],sug:2},
   aliens:{name:'Synthesizer',look:'Round tables on single pedestals, then a ring-shaped bench around a central glass reactor column of nanite-green brew. Tubes feed flasks on the ring, a centrifuge spins, and molecule holograms orbit overhead.',sizes:['Synth cell','Synthesizer','Synth ring','Wide ring','Synth halo'],sug:2},
   kaijin:{name:'Moon still',look:'Trapezoid and pentagonal low tables, then a pentagonal dais holding one great ranbiki still that grows with size. It pours into shell cups through bronze spouts, a bamboo pipe feeds the cooling bowl, and a pearl moon wheel turns from size 4.',sizes:['Moon pot','Moon still','Tide still','Great still','Moon hall'],sug:2}}}
};


/* ======================= shared kit for the remaining stations ======================= */
Object.assign(PSIZE,{sack:[56,72],bread:[64,40],books:[60,64],spool:[32,48],bolt:[40,92],sword:[32,96],spear:[18,164],shield:[60,60],bow:[40,110],gear:[48,48],mug:[40,40],flowers:[56,84],gem:[32,32],painting:[72,56],inkpot:[36,60],orb:[48,56],leaf:[48,40]});
Object.assign(PAINT,{
 sack(g){g.beginPath();g.moveTo(14,14);g.quadraticCurveTo(4,40,8,66);g.quadraticCurveTo(28,74,48,66);g.quadraticCurveTo(52,40,42,14);g.closePath();fs(g,'#c9ae7a');rr(g,16,6,24,10,4);fs(g,'#b89a62');g.strokeStyle='rgba(90,60,30,.5)';g.lineWidth=1.5;g.beginPath();g.moveTo(20,32);g.lineTo(36,32);g.stroke();},
 bread(g){g.beginPath();g.ellipse(32,24,28,14,0,0,TAU);fs(g,'#c98a3e');g.strokeStyle='rgba(255,230,180,.85)';g.lineWidth=2.5;for(let i=0;i<3;i++){g.beginPath();g.moveTo(18+i*12,15);g.lineTo(24+i*12,30);g.stroke();}},
 books(g){const C=['#8a2a24','#2a4a7a','#3a6a3a','#7a5a2a','#5a2a6a'];for(let i=0;i<5;i++){const h=40+(i*7)%18;rr(g,4+i*11,62-h,10,h,2);fs(g,C[i],1.8);g.fillStyle='rgba(255,220,140,.75)';g.fillRect(6+i*11,68-h,6,2);}},
 spool(g,w,h,c){rr(g,4,4,24,6,2);fs(g,'#8a5a32',1.5);rr(g,4,40,24,6,2);fs(g,'#8a5a32',1.5);rr(g,7,10,18,30,3);fs(g,c||'#a8322a',1.5);},
 bolt(g,w,h,c){rr(g,6,4,28,84,10);fs(g,c||'#a8322a');g.strokeStyle='rgba(255,255,255,.25)';g.lineWidth=2;for(let y=14;y<84;y+=10){g.beginPath();g.moveTo(9,y);g.lineTo(31,y);g.stroke();}},
 sword(g){g.beginPath();g.moveTo(16,2);g.lineTo(20,10);g.lineTo(20,64);g.lineTo(12,64);g.lineTo(12,10);g.closePath();fs(g,'#c8ccd2');rr(g,3,63,26,6,2);fs(g,'#c89b3c');rr(g,13,69,6,18,2);fs(g,'#6b4a30');g.beginPath();g.arc(16,90,4,0,TAU);fs(g,'#c89b3c',1.5);},
 spear(g){rr(g,7,24,4,138,2);fs(g,'#8a5a32',1.5);g.beginPath();g.moveTo(9,2);g.lineTo(15,24);g.lineTo(9,30);g.lineTo(3,24);g.closePath();fs(g,'#c8ccd2',1.5);},
 shield(g){g.beginPath();g.arc(30,30,26,0,TAU);fs(g,'#8a5a32',3);g.strokeStyle='#6e7378';g.lineWidth=4;g.beginPath();g.arc(30,30,22,0,TAU);g.stroke();g.beginPath();g.arc(30,30,8,0,TAU);fs(g,'#9aa1a8',2);},
 bow(g){g.strokeStyle=OL;g.lineWidth=6;g.beginPath();g.moveTo(10,4);g.quadraticCurveTo(44,55,10,106);g.stroke();g.strokeStyle='#8a5a32';g.lineWidth=3.5;g.stroke();g.strokeStyle='#eee';g.lineWidth=1;g.beginPath();g.moveTo(10,4);g.lineTo(10,106);g.stroke();},
 gear(g){g.beginPath();for(let i=0;i<24;i++){const a=i*TAU/24,r=i%2?20:15;g.lineTo(24+Math.cos(a)*r,24+Math.sin(a)*r);}g.closePath();fs(g,'#c89b3c',2);g.beginPath();g.arc(24,24,6,0,TAU);fs(g,'#5a4a30',1.5);},
 mug(g){rr(g,6,10,22,28,4);fs(g,'#8a5a32');g.strokeStyle=OL;g.lineWidth=4;g.beginPath();g.arc(30,24,7,-PI/2,PI/2);g.stroke();g.beginPath();g.ellipse(17,10,12,5,0,0,TAU);fs(g,'#f4ead0',1.5);},
 flowers(g){g.strokeStyle='#4c7a30';g.lineWidth=3;const F=[[14,22,'#d8352a'],[28,12,'#f0c040'],[42,24,'#f4f0e8'],[22,34,'#e0609a'],[36,36,'#d8352a']];for(const [x,y] of F){g.beginPath();g.moveTo(28,58);g.lineTo(x,y);g.stroke();}for(const [x,y,c] of F){for(let i=0;i<5;i++){g.beginPath();g.arc(x+Math.cos(i*TAU/5)*4,y+Math.sin(i*TAU/5)*4,3.5,0,TAU);fs(g,c,1);}g.beginPath();g.arc(x,y,2.5,0,TAU);fs(g,'#f6d040',.5);}rr(g,14,56,28,26,4);fs(g,'#a8663f');},
 gem(g,w,h,c){g.beginPath();g.moveTo(16,2);g.lineTo(30,12);g.lineTo(16,30);g.lineTo(2,12);g.closePath();fs(g,c||'#c03040',2);g.fillStyle='rgba(255,255,255,.55)';g.beginPath();g.moveTo(16,2);g.lineTo(22,12);g.lineTo(10,12);g.closePath();g.fill();},
 painting(g){rr(g,2,2,68,52,2);fs(g,'#c89b3c',3);const gr=g.createLinearGradient(0,8,0,48);gr.addColorStop(0,'#8fc3e8');gr.addColorStop(1,'#f2d9a8');g.fillStyle=gr;g.fillRect(8,8,56,40);g.fillStyle='#4f7a46';g.beginPath();g.moveTo(8,40);g.quadraticCurveTo(30,26,64,38);g.lineTo(64,48);g.lineTo(8,48);g.fill();},
 inkpot(g){rr(g,6,34,24,22,5);fs(g,'#1d1d24');g.strokeStyle=OL;g.lineWidth=3;g.beginPath();g.moveTo(18,36);g.lineTo(30,4);g.stroke();g.strokeStyle='#efe6d0';g.lineWidth=5;g.beginPath();g.moveTo(26,14);g.lineTo(32,2);g.stroke();},
 orb(g,w,h,c){rr(g,10,42,28,12,3);fs(g,'#c89b3c');g.beginPath();g.arc(24,24,20,0,TAU);fs(g,'rgba(180,220,255,.9)');g.fillStyle=c||'#8ff6ff';g.beginPath();g.arc(24,24,9,0,TAU);g.fill();hl(g,24,24,14);},
 leaf(g){for(let i=0;i<4;i++){rr(g,4+i*4,4+i*6,34,22,2);fs(g,i%2?'#e8c050':'#f2d468',1.5);}}
});
const RW=(k,a,b,c)=>k.race==='dwarves'?a:k.race==='aliens'?b:c;
function lay(n,W,D,mech=0){const Lb=W-.15-mech,Dd=n===5?1.65:1.05,zc=n===5?-.6:-.4;return {Lb,Dd,zc,cx:-W/2+.075+Lb/2,mx:W/2-.075-mech/2,gz:(zc+Dd/2+D/2)/2,fz:zc+Dd/2};}
function hand(n){return n===1?{x:-.3,z:0,w:1.2,d:.55}:{x:0,z:-.35,w:1.7,d:.65};}
function bench(k,w,d,x,z,h=.45,y0=0){const R=k.race;
 if(R==='dwarves'){const lw=Math.min(.3,w*.2);k.slab('oct',w,d,.08,'wood',x,y0+h-.08,z,{bevel:.015});for(const s of[-1,1])k.slab('oct',lw,d*.8,h-.08,'stone',x+s*(w/2-lw/2-.05),y0,z,{bevel:.012});return y0+h;}
 if(R==='aliens'){const t=w/d>1.5?'stadium':'circle';k.slab(t,w*.6,d*.6,.04,'darkmetal',x,y0,z);k.slab(t,w*.42,Math.min(.24,d*.4),h-.1,'darkwood',x,y0+.04,z,{bevel:.04});k.slab(t,w,d,.07,'wood',x,y0+h-.07,z,{bevel:.025});k.act(k.band(t,w+.02,d+.02,.012,'rune',x,y0+h-.045,z,.012));return y0+h;}
 h*=.78;k.slab('trap',w,d,.05,'darkwood',x,y0+h-.05,z,{bevel:.01});k.slab('trap',w+.05,d+.05,.014,'brass',x,y0+h-.064,z);fitPts('trap',w-.12,d-.1).forEach(([lx,ly])=>k.box(.05,h-.064,.05,'wood',x+lx,y0,z-ly));return y0+h;}
function base(k,w,d,x,z,n,t){if(k.race==='dwarves')return plinth(k,w,d,x,z,n===5?3:2);if(k.race==='aliens')return hover(k,t||'stadium',w,d,x,z);return dais(k,w,d,x,z,n===5?3:2);}
function frame(k,x,z,span,h,y0=0,ax='z'){const g=k.grp(x,0,z);if(ax==='x')g.rotation.y=PI/2;k.into(g,()=>{const R=k.race;
 if(R==='dwarves'){for(const s of[-1,1]){k.box(.07,h-y0,.07,'darkwood',0,y0,s*span/2);k.box(.09,.03,.09,'brass',0,h-.1,s*span/2);}k.box(.08,.06,span+.1,'darkwood',0,h-.06,0);}
 else if(R==='aliens'){for(const s of[-1,1])k.slab('stadium',.09,.12,h-y0-.05,'wood',0,y0,s*span/2,{bevel:.03});k.slab('stadium',.1,span+.14,.06,'darkwood',0,h-.07,0,{bevel:.025});k.act(k.box(.02,.012,span,'rune',0,h-.082,0));}
 else{for(const s of[-1,1])k.box(.07,h-y0-.03,.07,'wood',0,y0,s*span/2);k.box(.09,.045,span+.34,'darkwood',0,h-.045,0);k.box(.06,.04,span+.12,'wood',0,h-.17,0);}});return g;}
function lampPost(k,x,z,y0=0){const R=k.race;if(R==='aliens'){k.slab('stadium',.06,.06,.7-y0,'darkwood',x,y0,z,{bevel:.02});k.prop('lampA',x,.7,z,.16,{glow:'#8ff6ff'});return;}
 k.box(.05,.86-y0,.05,R==='kaijin'?'wood':'darkwood',x,y0,z);k.box(.16,.03,.03,'darkwood',x+.06,.83,z);k.prop(R==='kaijin'?'lampK':'lampD',x+.12,.82,z,.18,{hang:1,glow:R==='kaijin'?'#ffb070':'#ffa040'});}
const PH={saw:.3,hammer:.22,axe:.28,tongs:.3,chisel:.18,peel:.4,herbs:.22,spool:.08,bolt:.3,sword:.34,spear:.5,shield:.22,bow:.36,books:.14,gear:.12};
function toolRail(k,x,z,w,tools,y0=0){for(const s of[-1,1])k.box(.05,.86-y0,.05,k.race==='kaijin'?'wood':'darkwood',x+s*w/2,y0,z);k.box(w+.06,.05,.05,'darkwood',x,.81,z);tools.forEach((t,i)=>k.prop(t,x-w/2+.12+i*(w-.24)/Math.max(1,tools.length-1),.81,z+.03,PH[t]||.2,{hang:1}));}
function brazier(k,x,z,y0=0,h=.45){const R=k.race;if(R==='dwarves'){for(let i=0;i<3;i++){const a=i*TAU/3;k.box(.025,h,.025,'darkmetal',x+Math.cos(a)*.07,y0,z+Math.sin(a)*.07);}k.cyl(.12,.07,.08,'darkmetal',x,y0+h,z,8);}
 else if(R==='aliens'){k.slab('circle',.12,.12,h,'wood',x,y0,z,{bevel:.03});k.cyl(.12,.08,.06,'darkmetal',x,y0+h,z,12);}else{k.cyl(.05,.08,h,'stone',x,y0,z,5);k.cyl(.12,.07,.07,'stone',x,y0+h,z,5);}
 k.sprite('flame',k.col('fire'),x,y0+h+.12,z,.12,.24,{flicker:1});k.sprite('glow',k.col('fire'),x,y0+h+.1,z,.4,.4,{opacity:.6,flicker:.3});}
function fume(k,x,y,z,s=1){if(k.race==='kaijin')k.emit({type:'bubble',color:'#dff6ff',normal:true,x,y,z,n:10,life:2.4,vel:[0,.22,0],spread:.08*s,drift:.12,size:[.03,.06],opacity:.9});
 else k.emit({type:'smoke',color:k.race==='aliens'?'#eef6ff':'#8d8781',normal:true,x,y,z,n:10,life:k.race==='aliens'?2.2:3,vel:[.01,.2,.01],spread:.05*s,drift:.07,size:[.1*s,.4*s],opacity:.5});}
function porthole(k,x,py,fz,ls='fire'){k.cyl(.075,.075,.02,'darkmetal',x,py-.01,fz).rotation.x=PI/2;k.act(k.cyl(.062,.062,.012,ls,x,py-.006,fz+.012)).rotation.x=PI/2;k.tor(.075,.016,'brass',x,py,fz+.012);k.sprite('glow',k.col(ls),x,py,fz+.08,.36,.36,{flicker:.3,opacity:.8});}
function portK(k,x,py,fz,ls='fire'){k.tor(.05,.013,'darkmetal',x,py,fz);k.act(k.cyl(.04,.04,.006,ls,x,py-.003,fz)).rotation.x=PI/2;k.sprite('glow',k.col(ls),x,py,fz+.06,.22,.22,{opacity:.7,flicker:.3});}
function furnace(k,w,d,h,x,z,o={}){const R=k.race,m=o.mouths??1,ch=o.chim??1,y0=o.y0||0,ls=o.ls||'fire';let top;const fz=z+d/2;
 if(R==='dwarves'){const b1=h*.42,b2=h*.3;k.slab('oct',w,d,b1,'brick',x,y0,z,{bevel:.012});k.slab('oct',w-.14,d-.14,b2,'brick',x,y0+b1,z,{bevel:.012});k.band('oct',w+.012,d+.012,.03,'darkstone',x,y0+b1-.045,z,.012);k.act(k.band('oct',w+.018,d+.018,.012,'rune',x,y0+b1-.036,z,.012));top=y0+b1+b2;
  if(o.dome){const rb=(Math.min(w,d)-.14)/2;k.cyl(rb*.35,rb,h*.26,'brick',x,top,z,8);top+=h*.26;}
  const sp=m>1?Math.min(.55,(w-.3)/(m-1)):0;for(let i=0;i<m;i++)fireMouth(k,x+(i-(m-1)/2)*sp,fz-.02,y0);}
 else if(R==='aliens'){const t=w/d>1.4?'stadium':'circle';k.slab(t,w+.08,d+.08,.05,'darkmetal',x,y0,z);k.act(k.band(t,w+.11,d+.11,.012,'rune',x,y0+.04,z,.012));const bh=h*.52;k.slab(t,w,d,bh,'brick',x,y0+.05,z,{bevel:.05});k.band(t,w+.02,d+.02,.03,'brass',x,y0+.05+bh-.06,z,.02);
  const cc=h*.4;k.slab(t,w-.06,d-.06,cc,'brick',x,y0+.05+bh-.03,z,{bevel:Math.min(cc/2.3,(d-.06)/4)});top=y0+.02+bh+cc;const py=y0+.05+bh*.45,sp=m>1?Math.min(.5,(w-.4)/(m-1)):0;for(let i=0;i<m;i++)porthole(k,x+(i-(m-1)/2)*sp,py,fz,ls);}
 else{const b1=h*.5,b2=h*.28;k.slab('pent',w,d,b1,'brick',x,y0,z,{bevel:.01});k.slab('pent',w+.05,d+.05,.026,'darkwood',x,y0+b1-.018,z);k.slab('pent',w*.72,d*.72,b2,'brick',x,y0+b1+.008,z,{bevel:.01});k.slab('pent',w*.72+.05,d*.72+.05,.026,'darkwood',x,y0+b1+b2-.01,z);top=y0+b1+b2+.016;
  const py=y0+b1*.45,sp=m>1?Math.min(.3,(w*.5)/(m-1)):0;for(let i=0;i<m;i++)portK(k,x+(i-(m-1)/2)*sp,py,fz+.004,ls);}
 const cTop=o.cTop||Math.min(.92,top+.22),cr=o.cr||(.05+w*.025),xs=ch>=2?[-w*.22,w*.22]:ch===1?[0]:[];
 xs.forEach(ox=>{const cx=x+ox,cz=z-d*.12;if(R==='aliens'){k.cyl(cr*.8,cr*.9,cTop-top+.05,'darkmetal',cx,top-.05,cz,12);k.cyl(cr,cr,.02,'brass',cx,cTop-.02,cz,12);}else{k.cyl(cr*.8,cr,cTop-top+.05,'brick',cx,top-.05,cz,R==='dwarves'?8:5);k.cyl(cr*.95,cr*.95,.03,R==='dwarves'?'soot':'darkwood',cx,cTop-.03,cz,R==='dwarves'?8:5);}if(o.smoke!==false)fume(k,cx,cTop,cz);});
 k.light(x,y0+.25,fz+.35,k.col(ls),1.4,2.6);return {top,fz};}
function vessel(k,r,h,x,y,z,ls='liquid',o={}){const R=k.race;
 if(R==='dwarves'){if(o.stone){k.cyl(r,r*1.05,h,'stone',x,y,z,8);k.cyl(r*.86,r*.86,.006,ls,x,y+h-.03,z,8);}else{k.cyl(r,r*.9,h,'darkwood',x,y,z,12);for(const f of[.18,.82])k.tor(r*(1-.05*f)+.004,.008,'darkmetal',x,y+h*f,z,TAU,16).rotation.x=PI/2;k.cyl(r*.88,r*.88,.006,ls,x,y+h-.03,z,12);}}
 else if(R==='aliens'){k.cyl(r*1.05,r*1.08,.05,'darkmetal',x,y,z,16);k.cyl(r,r,h-.08,'glass',x,y+.05,z,16);k.cyl(r*.9,r*.9,(h-.08)*.7,ls,x,y+.055,z,16);k.cyl(r*1.05,r*1.05,.03,'wood',x,y+h-.03,z,16);k.tor(r*1.06,.01,'brass',x,y+h-.03,z,TAU,20).rotation.x=PI/2;}
 else{k.cyl(r,r*.92,h,'wood',x,y,z,5);k.cyl(r*1.07,r*1.07,.025,'darkwood',x,y+h-.012,z,5);k.cyl(r*1.01,r*.97,.025,'brass',x,y+h*.35,z,5);k.cyl(r*.86,r*.86,.006,ls,x,y+h-.03,z,5);}}
function wheelR(k,x,y,z,r,sp=2,ax='z'){const R=k.race,g=k.grp(x,y,z);if(ax==='x')g.rotation.y=PI/2;const inner=k.grp();g.add(inner);k.cur=inner;
 if(R==='dwarves'){k.tor(r,.025,'darkwood',0,0,0,TAU,24);for(let i=0;i<3;i++)k.box(.025,2*r,.02,'darkwood',0,-r,0).rotation.z=i*PI/3;k.rod(.04,.06,'brass',0,0,0,'z');}
 else if(R==='aliens'){k.tor(r,.03,'wood',0,0,0,TAU,24);k.act(k.tor(r-.04,.01,'rune',0,0,0,TAU,24));for(let i=0;i<2;i++)k.box(.02,2*r,.02,'copper',0,-r,0).rotation.z=i*PI/2+PI/4;k.rod(.04,.06,'darkwood',0,0,0,'z');}
 else{k.tor(r,.022,'wood',0,0,0,TAU,24);for(let i=0;i<4;i++)k.box(.016,2*r,.016,'darkwood',0,-r,0).rotation.z=i*PI/4;k.rod(.04,.06,'brass',0,0,0,'z');}
 k.cur=g.parent;k.spin(inner,'z',sp);return g;}
function gear3D(k,x,y,z,r,sp,ax='z'){const g=k.grp(x,y,z);if(ax==='y')g.rotation.x=PI/2;const inner=k.grp();g.add(inner);k.cur=inner;k.cyl(r,r,.03,'brass',0,-.015,0,12).rotation.x=PI/2;const nt=Math.max(8,Math.round(r*70));for(let i=0;i<nt;i++){const a=i*TAU/nt;k.box(.02,.025,.03,'brass',Math.cos(a)*r,Math.sin(a)*r-.0125,0).rotation.z=a;}k.rod(.02,.06,'darkmetal',0,0,0,'z');k.cur=g.parent;k.spin(inner,'z',sp);return g;}
function chair(k,x,y,z,s=1,rot=0){const g=k.grp(x,y,z);g.rotation.y=rot;k.into(g,()=>{k.box(.3*s,.03,.28*s,'plank',0,.22*s,0);for(const a of[-1,1])for(const b of[-1,1])k.box(.03,.22*s,.03,'plank',a*.13*s,0,b*.12*s);for(const a of[-1,1])k.box(.03,.25*s,.03,'plank',a*.13*s,.25*s,-.12*s);k.box(.3*s,.06,.02,'plank',0,.42*s,-.12*s);});}
function statue(k,x,y,z,s){k.box(.34*s,.3*s,.28*s,'marble',x,y,z);k.cyl(.1*s,.13*s,.32*s,'marble',x,y+.3*s,z,10);k.sph(.08*s,'marble',x,y+.7*s,z,{ws:10,hs:7});k.beam([x-.1*s,y+.58*s,z],[x-.2*s,y+.42*s,z+.06*s],.045*s,'marble');k.beam([x+.1*s,y+.58*s,z],[x+.2*s,y+.72*s,z],.045*s,'marble');}
function dressForm(k,x,y,z,c){k.cyl(.012,.012,.32,'darkwood',x,y,z,6);k.cyl(.07,.07,.02,'darkwood',x,y,z,8);k.cyl(.08,.1,.22,c,x,y+.32,z,10);k.sph(.025,'darkwood',x,y+.57,z,{ws:6,hs:5});}
function dummy(k,x,y,z){k.cyl(.03,.03,.6,'darkwood',x,y,z,6);k.box(.36,.04,.04,'darkwood',x,y+.46,z);k.cyl(.09,.1,.24,'fibre',x,y+.3,z,8);k.sph(.07,'fibre',x,y+.64,z,{ws:8,hs:6});}
function stack(k,x,z,y0=0,slot='stoneblock'){for(let i=0;i<3;i++)for(let j=0;j<2;j++)k.box(.13,.11,.13,slot,x+(j-.5)*.14,y0+i*.11,z+((i+j)%2-.5)*.03);}
const GOOD={planks:(k,x,z)=>planks(k,x,z,.55,4,2),logs:(k,x,z)=>logPile(k,x,z,.5,2),bricks:(k,x,z)=>bricks(k,x,z,4),clay:(k,x,z)=>clayPile(k,x,z,.13),pots:potProps,coal:(k,x,z)=>coalBin(k,x,z,.8),
 basket:(k,x,z)=>basket(k,x,z),fibre:(k,x,z)=>basket(k,x,z,'fibre'),berries:(k,x,z)=>basket(k,x,z,'wine'),glowcaps:(k,x,z)=>{basket(k,x,z,'turf');k.prop('glowcap',x,.14,z,.1);},crate:(k,x,z)=>crate(k,x,z),rack:(k,x,z)=>rack(k,x,z),
 stone:(k,x,z)=>stack(k,x,z),rubble:(k,x,z)=>{for(let i=0;i<7;i++)k.lump(.05+hash(i+x)*.03,'stone',x+(hash(i*3+x)-.5)*.25,.03,z+(hash(i*7+z)-.5)*.2);},
 ore:(k,x,z)=>{for(let i=0;i<9;i++)k.lump(.045,i%3?'ore':'darkstone',x+(hash(i*3+x)-.5)*.24,.035+(i>5?.05:0),z+(hash(i*7+z)-.5)*.18);},
 ingots:(k,x,z)=>{for(let l=0;l<3;l++)for(let i=0;i<3-l;i++)k.box(.12,.04,.05,['iron','silver','gold'][(i+l)%3],x+(i-(2-l)/2)*.13,l*.04,z);},
 sacks:(k,x,z)=>{k.prop('sack',x-.07,0,z,.22);k.prop('sack',x+.08,0,z+.04,.2);},
 bolts:(k,x,z)=>['#a8322a','#2f5d8a','#d8c36a'].forEach((c,i)=>k.prop('bolt',x-.1+i*.1,0,z+(i%2)*.04,.24,{c})),
 spools:(k,x,z)=>{k.box(.3,.04,.2,'darkwood',x,0,z);['#a8322a','#2f5d8a','#e8e0c8','#5e8f3b'].forEach((c,i)=>k.prop('spool',x-.1+i*.07,.04,z,.09,{c}));},
 books:(k,x,z)=>{k.box(.3,.04,.2,'darkwood',x,0,z);k.prop('books',x-.06,.04,z,.14);k.prop('books',x+.08,.04,z+.03,.12);},
 paper:(k,x,z)=>{k.box(.26,.06,.2,'parchment',x,0,z);k.box(.24,.05,.18,'parchment',x+.01,.06,z);},
 glass:(k,x,z)=>{k.box(.3,.03,.18,'darkwood',x,0,z);for(let i=0;i<4;i++)k.box(.26,.2,.01,'glassgood',x,.03,z-.06+i*.04).rotation.x=-.15;},
 bread:(k,x,z)=>{k.box(.3,.05,.22,'darkwood',x,0,z);k.prop('bread',x-.06,.05,z,.09);k.prop('bread',x+.07,.05,z+.04,.08);},
 weapons:(k,x,z)=>{k.box(.3,.04,.12,'darkwood',x,0,z);k.prop('spear',x-.1,.04,z,.5);k.prop('sword',x,.04,z,.34);k.prop('shield',x+.1,.04,z+.03,.22);},
 gems:(k,x,z)=>{k.box(.26,.05,.18,'darkwood',x,0,z);['#c03040','#3050c0','#30a060','#e8e8ff'].forEach((c,i)=>k.prop('gem',x-.09+i*.06,.05,z,.05,{c}));},
 flowers:(k,x,z)=>k.prop('flowers',x,0,z,.26),barrel:(k,x,z)=>vessel(k,.12,.3,x,0,z,'wine'),
 sand:(k,x,z)=>{k.sph(.16,'sand',x,0,z,{tl:PI/2}).scale.y=.45;},tools:(k,x,z)=>{k.box(.3,.04,.14,'darkwood',x,0,z);k.prop('hammer',x-.08,.04,z,.18);k.prop('tongs',x+.06,.04,z,.24);},
 candles:(k,x,z)=>{k.box(.26,.04,.16,'darkwood',x,0,z);for(let i=0;i<3;i++){k.prop('candle',x-.08+i*.08,.04,z,.09+i*.02);k.sprite('flame',k.col('fire'),x-.08+i*.08,.04+.1+i*.02,z,.03,.06,{flicker:1,active:false});}},
 mugs:(k,x,z)=>{k.box(.3,.05,.2,'darkwood',x,0,z);k.prop('mug',x-.08,.05,z,.08);k.prop('mug',x+.06,.05,z+.04,.08);},gold:(k,x,z)=>{k.box(.26,.04,.18,'darkwood',x,0,z);k.prop('leaf',x,.04,z,.08);},
 lenses:(k,x,z)=>{k.box(.26,.05,.18,'darkwood',x,0,z);for(let i=0;i<3;i++)k.cyl(.035,.035,.01,'glass',x-.07+i*.07,.05,z,10);}};
function goods(k,W,gz,list){list.forEach(t=>k.defer(t));}

/* ======================= remaining stations, part 1 ======================= */
Object.assign(GOOD,{plates:(k,x,z)=>{for(let i=0;i<5;i++)k.box(.26,.012,.18,'iron',x+(hash(i+x)-.5)*.02,i*.013,z);},coils:(k,x,z)=>{for(let i=0;i<3;i++)k.tor(.07,.02,'copper',x-.1+i*.1,.02,z,TAU,16).rotation.x=PI/2;},
 cogs:(k,x,z)=>{k.box(.26,.04,.18,'darkwood',x,0,z);for(let i=0;i<3;i++)k.prop('gear',x-.08+i*.08,.04,z,.07);},herbs:(k,x,z)=>basket(k,x,z),crystals:(k,x,z)=>{k.box(.26,.04,.18,'darkwood',x,0,z);k.prop('crystal',x,.04,z,.12,{c:'#c9a0ff'});},
 jars:(k,x,z)=>{k.box(.3,.04,.18,'darkwood',x,0,z);k.prop('jar',x-.08,.04,z,.1,{c:LQ[3]});k.prop('jar',x+.06,.04,z+.03,.09,{c:LQ[2]});}});
function lathe(k,x,y,z,len){for(const s of[-1,1])k.box(.1,.16,.12,RW(k,'darkmetal','wood','wood'),x+s*len/2,y,z);const g=k.grp(x,y+.11,z);k.into(g,()=>{k.rod(.012,len,'metal',0,0,0,'x');k.rod(.05,len*.6,'plank',0,0,0,'x');});k.spin(g,'x',8);if(k.race==='aliens')k.act(k.box(len*.9,.01,.01,'rune',x,y+.17,z+.07));if(k.race==='kaijin')k.box(len+.14,.025,.14,'darkwood',x,y+.16,z);}
function anvil(k,x,y,z,s){k.cyl(.12*s,.14*s,.3*s,'darkwood',x,y,z,10);const t=y+.3*s;k.box(.26*s,.06*s,.12*s,'darkmetal',x,t,z);k.box(.12*s,.08*s,.09*s,'darkmetal',x,t+.06*s,z);k.box(.3*s,.07*s,.13*s,'darkmetal',x,t+.14*s,z);k.cyl(0,.045*s,.14*s,'darkmetal',x+.22*s,t+.105*s,z,8).rotation.z=-PI/2;return t+.21*s;}
function shapeT(k){return RW(k,'oct','circle','pent');}
function segN(k){return RW(k,8,16,5);}

/* carpentry.joinery_bench */
function joinery(k,n,W,D){
 if(n<=2){const h=hand(n),t=bench(k,h.w,h.d,h.x,h.z);k.box(.12,.1,.1,'darkmetal',h.x-h.w/2+.12,t,h.z+h.d/2-.07);planks(k,h.x+h.w*.15,h.z-.06,h.w*.4,2,2,t);k.prop('hammer',h.x-.2,t,h.z+.12,.12);k.prop('chisel',h.x-.08,t,h.z+.14,.1);
  if(n===1){chair(k,.62,0,.05,.9,-.5);dress(k,h.w,h.d,h.x,h.z,1,W,D);return;}
  chair(k,.8,0,.25,.85,-.6);toolRail(k,0,-.88,1.6,['saw','hammer','axe','chisel']);goods(k,1.4,.62,['planks','logs']);dress(k,h.w,h.d,h.x,h.z,2,W,D);return;}
 const L=lay(n,W,D),top=base(k,L.Lb,L.Dd,L.cx,L.zc,n),bw=L.Lb*.58,bx=L.cx-L.Lb*.18,bz=L.zc+.14,t=bench(k,bw,.5,bx,bz,.45,top);
 k.box(.14,.1,.12,'darkmetal',bx-bw/2+.14,t,bz+.17);planks(k,bx+bw*.1,bz-.05,bw*.45,2,2,t);k.prop('hammer',bx-bw*.25,t,bz+.1,.12);k.prop('chisel',bx-bw*.18,t,bz+.12,.1);k.prop('saw',bx+bw*.38,t,bz+.06,.2);
 const lz=L.zc-L.Dd/2+.16,lw=bw*.8;k.box(lw,.3,.12,RW(k,'darkwood','wood','darkwood'),bx,top,lz);lathe(k,bx,top+.3,lz,lw*.85);if(n>=4)wheelR(k,bx+lw/2+.14,top+.42,lz,.15,3);
 chair(k,L.cx+L.Lb*.32,top,bz,1.05,-.5);
 if(n===5){toolRail(k,L.cx+L.Lb*.3,L.zc-L.Dd/2+.12,.9,['saw','axe','hammer','chisel'],top);const bxx=L.cx+L.Lb*.3,bzz=L.zc+.5;for(const s of[-1,1])k.box(.7,.05,.04,'plank',bxx,top+.15,bzz+s*.18);k.box(.04,.3,.4,'plank',bxx-.35,top,bzz);k.box(.04,.2,.4,'plank',bxx+.35,top,bzz);}
 lampPost(k,L.cx-L.Lb/2+.14,L.fz-.18,top);dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L.gz,n===5?['planks','planks','logs','crate','logs']:['planks','logs','crate']);}

/* kiln.charcoal_clamp */
const CD=[0,[.9,.7,.38],[1.3,1.0,.46],[2.0,1.1,.52],[2.7,1.15,.58],[3.1,1.6,.64]];
function clamp(k,n,W,D){const R=k.race,[w,d,h]=CD[n],cx=n===1?-.4:0,cz=D===1?0:-D/2+d/2+.14,t=w>d*1.4?'stadium':'circle';let y=0;
 if(R==='dwarves'){k.band('oct',w+.16,d+.16,.16,'stone',cx,0,cz,.09);k.act(k.band('oct',w+.172,d+.172,.012,'rune',cx,.12,cz,.012));}else if(R==='kaijin')y=dais(k,w+.22,d+.22,cx,cz,1);else y=hover(k,t,w+.16,d+.16,cx,cz);
 if(R==='aliens'){k.slab(t,w,d,h,'brick',cx,y,cz,{bevel:Math.min(h*.45,d/4)});k.band(t,w+.02,d+.02,.03,'brass',cx,y+.06,cz,.02);}
 else{const m=k.sph(1,'soil',cx,y,cz,{tl:PI/2,ws:16,hs:6});m.scale.set(w/2,h,d/2);for(let i=0;i<Math.round(w*3);i++){const a=hash(i*5.3+n)*TAU,q=.5+hash(i*2.1)*.35;k.sph(.08,'turf',cx+Math.cos(a)*w/2*q,y+h*Math.sqrt(1-q*q)*.97,cz+Math.sin(a)*d/2*q,{ws:6,hs:4}).scale.y=.35;}}
 const nv=[0,1,1,2,3,4][n];for(let i=0;i<nv;i++){const off=(i-(nv-1)/2)*w*.22,vy=y+h*Math.sqrt(Math.max(.05,1-(off/(w/2))**2))-.03;k.cyl(.03,.035,.1,RW(k,'darkmetal','darkmetal','bamboo'),cx+off,vy,cz,RW(k,8,12,6));if(R==='dwarves')k.cyl(.045,.045,.02,'brass',cx+off,vy+.1,cz,8);fume(k,cx+off,vy+.12,cz,.8);}
 const np=Math.max(1,nv);for(let i=0;i<np;i++){const px=cx+(i-(np-1)/2)*w*.25,pz=cz+d/2*.9;k.act(k.box(.1,.05,.03,'fire',px,y+.01,pz));k.sprite('glow',k.col('fire'),px,y+.05,pz+.05,.3,.3,{opacity:.7,flicker:.4});}
 if(R==='kaijin'){const pts=[];for(let j=0;j<=24;j++){const a=j/24*TAU;pts.push([cx+Math.cos(a)*(w/2+.02),y+.05,cz+Math.sin(a)*(d/2+.02)]);}k.tube(pts,.02,'rope',48);for(const s of[-1,0,1])k.sprite('shide','#ffffff',cx+s*w*.2,y+.02,cz+d/2+.03,.05,.12,{normal:true,active:false});}
 k.light(cx,.2,cz+d/2+.3,k.col('fire'),1.1,2.2);
 if(n===1){k.defer('logs');k.defer('coal');return;}dress(k,w+.2,d+.2,cx,cz,n,W,D);goods(k,W,(cz+d/2+D/2)/2+.04,n>=4?['logs','logs','coal','coal','logs']:['logs','coal','logs']);}

/* masonry.stonecutter */
function stonecut(k,n,W,D){
 if(n<=2){const h=hand(n),t=bench(k,h.w,h.d,h.x,h.z,.38),bs=n===1?.3:.4,bx=h.x-.1,fx=bx+bs*.15;k.box(bs,bs*.6,bs*.75,'stoneblock',bx,t,h.z);k.box(.004,bs*.55,bs*.78,'soot',fx,t+bs*.05,h.z);
  k.box(.02,.02,bs*1.1,'darkwood',fx,t+bs*.6+.18,h.z);for(const s of[-1,1])k.box(.02,.22,.02,'darkwood',fx,t+bs*.6-.04,h.z+s*bs*.55);k.box(.006,.03,bs*1.1,'metal',fx,t+bs*.6-.04,h.z);
  k.emit({type:'dust',color:'#d8d0c0',normal:true,x:fx,y:t+bs*.3,z:h.z+bs*.35,n:8,life:1,vel:[0,.1,.1],spread:.06,drift:.3,g:.3,size:[.03,.06],opacity:.8});k.prop('chisel',h.x+.3,t,h.z+.1,.1);k.prop('hammer',h.x+.42,t,h.z-.06,.12);
  if(n===1){k.defer('stone');k.defer('sand');dress(k,h.w,h.d,h.x,h.z,1,W,D);return;}goods(k,W,.62,['stone','rubble','sand','stone']);dress(k,h.w,h.d,h.x,h.z,2,W,D);return;}
 const {r,dx,pe,cxb,Lb,Dd,zc}=sawBase(n,W),top=base(k,Lb,Dd,cxb,zc,n),bx0=-W/2+.2,bx1=pe-.12,sx=bx0+(bx1-bx0)*.55;
 for(const s of[-1,1]){k.box(bx1-bx0,.05,.05,'darkmetal',(bx0+bx1)/2,.4,zc+s*.18);for(let xx=bx0+.05;xx<=bx1;xx+=.55)k.box(.07,.4-top,.07,RW(k,'stone','wood','wood'),xx,top,zc+s*.18);}
 k.box(.9,.05,.45,RW(k,'wood','darkwood','darkwood'),sx-.15,.45,zc);k.box(.7,.32,.4,'stoneblock',sx-.15,.5,zc);k.box(.004,.3,.42,'soot',sx,.51,zc);
 if(k.race==='aliens'){k.tor(.42,.03,'wood',sx,.42,zc,PI).rotation.y=PI/2;k.tor(.43,.012,'brass',sx,.42,zc,PI).rotation.y=PI/2;k.act(k.box(.006,.42,.006,'fire',sx,.42,zc));k.sprite('glow',k.col('fire'),sx,.6,zc+.05,.4,.4,{flicker:.4});k.emit({type:'spark',color:k.col('fire'),x:sx,y:.52,z:zc+.15,n:12,life:.6,vel:[0,.4,.1],spread:.05,drift:.8,g:2,size:[.03,.014]});}
 else{const g=k.grp(sx,.5,zc);k.into(g,()=>bladeDisc(k,n===5?.36:.33));k.spin(g,'z',-7);if(k.race==='dwarves'){k.tor(.4,.03,'darkmetal',sx,.5,zc,PI,8);}else frame(k,sx,zc,.62,.92,top,'z');
  k.emit({type:'bubble',color:'#bfe6ff',normal:true,x:sx,y:.8,z:zc+.05,n:8,life:.6,vel:[0,-.45,.05],spread:.04,drift:.1,size:[.02,.03],opacity:.8});}
 const cy=driveWheel(k,dx,zc,r);lineShaft(k,bx0+.3,pe-.02,zc,.22,[sx]);k.beam([pe-.07,.22,zc+.12],[dx,cy,zc+.12],.025,'leather');
 k.emit({type:'dust',color:'#d8d0c0',normal:true,x:sx,y:.55,z:zc+.2,n:10,life:1,vel:[0,.1,.15],spread:.08,drift:.3,g:.3,size:[.03,.07],opacity:.8});
 dress(k,Lb,Dd,cxb,zc,n,W,D);goods(k,W,n===5?.95:.62,n>=4?['stone','stone','rubble','sand','stone']:['stone','rubble','sand','stone']);}

/* masonry.carving_block */
function carving(k,n,W,D){const s=[0,.45,.6,.7,.75,.8][n];let x=n===1?-.3:0,z=n===1?0:-.3,y=0,L=null;
 if(n>=3){L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);x=L.cx-L.Lb*.12;z=L.zc;}
 const pw=.34*s+.2,pt=shapeT(k);k.slab(pt,pw,pw,.1,'stone',x,y,z,{bevel:.012});if(k.race==='kaijin')k.slab('pent',pw+.05,pw+.05,.026,'darkwood',x,y+.082,z);const sy=y+.1+(k.race==='kaijin'?.008:0);statue(k,x,sy,z,s);
 k.emit({type:'dust',color:'#e8e4dc',normal:true,x,y:sy+.4*s,z:z+.15,n:8,life:1,vel:[0,.08,.12],spread:.1,drift:.3,g:.25,size:[.03,.06],opacity:.8});
 const cx2=x+pw/2+.2;k.box(.18,.4,.12,RW(k,'darkwood','wood','wood'),cx2,y,z+.1);k.prop('chisel',cx2-.05,y+.4,z+.1,.12);k.prop('hammer',cx2+.05,y+.4,z+.12,.13);
 if(n>=4){if(k.race==='aliens'){const g=k.grp(x,sy+.45*s,z);k.into(g,()=>{k.tor(.36,.025,'wood',0,0,0,TAU,24).rotation.x=PI/2;for(let i=0;i<3;i++){const a=i*TAU/3;k.sph(.03,'brass',Math.cos(a)*.36,0,Math.sin(a)*.36);k.act(k.beam([Math.cos(a)*.34,0,Math.sin(a)*.34],[Math.cos(a)*.12,-.1,Math.sin(a)*.12],.006,'fire'));}});k.spin(g,'y',1.2);}
  else{const sl=RW(k,'darkwood','wood','bamboo');for(const a of[-1,1])for(const b of[-1,1])k.box(.04,.86-y,.04,sl,x+a*.32,y,z+b*.28);for(const b of[-1,1])k.box(.7,.03,.04,sl,x,y+.42,z+b*.28);k.box(.6,.025,.2,'plank',x,y+.45,z+.3);if(k.race==='kaijin')for(const a of[-1,1])k.tor(.03,.01,'rope',x+a*.32,y+.42,z+.28);}}
 if(n>=2){const rx=n===2?.65:L.cx+L.Lb*.3,rz=n===2?z+.1:z;const rs=RW(k,'stone','wood','brick');if(k.race==='aliens')k.slab('stadium',.16,.12,.5,rs,rx,y,rz,{bevel:.04});else k.cyl(.07,.09,.5,rs,rx,y,rz,segN(k));k.sprite('rune'+(n%4),k.col('rune'),rx,y+.3,rz+.1,.1,.1);k.sprite('glow',k.col('rune'),rx,y+.3,rz+.1,.3,.3,{opacity:.5,flicker:.2});}
 if(n===1){k.defer('stone');k.defer('rubble');dress(k,pw,pw,x,z,1,W,D);return;}if(L)dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L?L.gz:.62,n>=4?['stone','stone','rubble','tools','gems']:['stone','rubble','tools']);}

/* glassworks.glass_furnace */
const GF=[0,[.75,.7,.62],[1.0,.9,.68],[1.4,1.0,.74],[1.9,1.05,.8],[2.2,1.45,.86]];
function glassf(k,n,W,D){const [w,d,h]=GF[n],fx=n===1?-.5:-W/2+.1+w/2,fz=D===1?0:-D/2+d/2+.1;furnace(k,w,d,h,fx,fz,{mouths:[0,1,2,2,3,4][n],chim:n>=4?2:1,dome:true});
 const marver=(mx,mz)=>{const t=bench(k,.5,.38,mx,mz,.45);k.box(.36,.015,.24,'metal',mx,t,mz);for(let i=0;i<3;i++)k.rod(.008,.62,'darkmetal',mx+.05,t+.02,mz-.08+i*.08,'x');k.act(k.sph(.03,'molten',mx+.36,t+.03,mz));k.sprite('glow',k.col('fire'),mx+.36,t+.03,mz,.15,.15,{opacity:.7,flicker:.3});};
 if(n===1){k.defer('marver');return;}if(n===2){k.defer('marver');goods(k,W,.62,['sand','coal','glass']);dress(k,w,d,fx,fz,2,W,D);return;}
 const lx0=fx+w/2+.05,lx1=W/2-.1,ll=lx1-lx0,lc=(lx0+lx1)/2,sh=RW(k,'oct','stadium','pent');k.slab(sh,ll,.5,.3,'brick',lc,0,fz,{bevel:.012});if(k.race==='kaijin')k.slab('pent',ll+.05,.55,.026,'darkwood',lc,.282,fz);
 k.act(k.box(.16,.1,.02,'fire',lx1-.15,.08,fz+.255));k.sprite('glow',k.col('fire'),lx1-.15,.13,fz+.3,.3,.3,{opacity:.6,flicker:.3});for(let i=0;i<3;i++)k.prop(i%2?'vial':'bottle',lc-.2+i*.18,.3+(k.race==='kaijin'?.008:0),fz,.12,{c:LQ[i+1]});
 dress(k,w,d,fx,fz,n,W,D);const gz=(fz+d/2+D/2)/2;k.defer('marver');goods(k,W-.9,gz,n>=4?['sand','coal','glass','rack']:['sand','glass','rack']);}

/* ======================= remaining stations, part 2 ======================= */
function legs2(k,x,z,h,span,y0=0){for(const s of[-1,1]){if(k.race==='aliens')k.slab('stadium',.07,.1,h,'wood',x,y0,z+s*span/2,{bevel:.025});else k.box(.05,h,.05,RW(k,'darkwood','wood','wood'),x,y0,z+s*span/2);}}
function stoneWheel(k,x,y,z,r,th,sp){const g=k.grp(x,y,z);k.into(g,()=>{k.cyl(r,r,th,k.race==='aliens'?'copper':'stone',0,-th/2,0,18).rotation.x=PI/2;k.rod(r*.18,th+.02,'brass',0,0,0,'z');if(k.race==='aliens')k.act(k.tor(r,.01,'fire',0,0,0,TAU,24));});k.spin(g,'z',sp);return g;}
function trough(k,w,d,x,z,y0=0){if(k.race==='aliens'){k.slab('stadium',w,d,.1,'wood',x,y0,z,{bevel:.02});}else if(k.race==='kaijin'){k.slab('trap',w,d,.1,'wood',x,y0,z);k.slab('trap',w+.04,d+.04,.02,'darkwood',x,y0+.09,z);}else k.slab('oct',w,d,.1,'darkwood',x,y0,z);k.box(w*.85,.005,d*.7,'water',x,y0+.098,z);}
/* glassworks.grinding_wheel */
function grinder(k,n,W,D){
 if(n<=2){const r=n===1?.22:.26,x=n===1?-.4:-.45,z=n===1?0:-.35,cy=.1+r*.75;trough(k,2*r+.12,.22,x,z);legs2(k,x,z,cy+.04,.3);k.rod(.015,.34,'darkmetal',x,cy,z,'z');stoneWheel(k,x,cy,z,r,.08,5);k.box(.04,.04,.22,'darkmetal',x+r+.06,cy,z);k.box(.3,.02,.12,'darkwood',x,0,z+.25);
  k.emit({type:'spark',color:'#ffd27a',x:x+r,y:cy,z,n:8,life:.5,vel:[.3,.3,0],spread:.03,drift:.6,g:1.5,size:[.025,.01]});
  if(n===1){k.defer('gems');k.defer('lenses');dress(k,.6,.3,x,z,1,W,D);return;}
  const t=bench(k,.8,.5,.4,z,.45);const g=k.grp(.4,t,z);k.into(g,()=>{k.cyl(.15,.15,.02,'stone',0,0,0,16);k.cyl(.02,.02,.06,'brass',0,.02,0,8);});k.spin(g,'y',4);k.prop('gem',.7,t,z,.05,{c:'#3050c0'});k.prop('gem',.12,t,z+.1,.05,{c:'#c03040'});
  goods(k,W,.62,['glass','gems','lenses']);dress(k,1.2,.5,0,z,2,W,D);return;}
 const L=lay(n,W,D,1.0),top=base(k,L.Lb,L.Dd,L.cx,L.zc,n),r=[0,0,0,.36,.4,.42][n],cy=r+.07,wx=L.mx;
 trough(k,2*r+.14,.3,wx,L.zc);legs2(k,wx,L.zc,cy+.04,.36);k.rod(.02,.44,'darkmetal',wx,cy,L.zc,'z');stoneWheel(k,wx,cy,L.zc,r,.12,4);k.box(.05,.05,.28,'darkmetal',wx-r-.07,cy,L.zc);
 k.emit({type:'spark',color:'#ffd27a',x:wx-r,y:cy,z:L.zc,n:10,life:.5,vel:[-.3,.3,0],spread:.03,drift:.6,g:1.5,size:[.025,.01]});
 const bw=L.Lb*.7,t=bench(k,bw,.5,L.cx,L.zc+.05,.45,top),nl=n-2;for(let i=0;i<nl;i++){const lx=L.cx-bw*.3+i*(bw*.6/Math.max(1,nl-1)),g=k.grp(lx,t,L.zc+.05);k.into(g,()=>{k.cyl(.13,.13,.02,'stone',0,0,0,16);k.cyl(.02,.02,.06,'brass',0,.02,0,8);});k.spin(g,'y',4+i);}
 k.rod(.015,L.mx-r-(L.cx+bw/2)+.1,'darkmetal',(L.mx-r+L.cx+bw/2)/2,t-.05,L.zc-.15,'x');['#c03040','#3050c0','#30a060','#e8e8ff'].forEach((c,i)=>k.prop('gem',L.cx-bw*.4+i*.1,t,L.zc+.22,.05,{c}));
 if(k.race==='kaijin')k.tube([[wx-.3,.85,L.zc-.3],[wx-.1,.86,L.zc-.1],[wx-.05,cy+r+.05,L.zc]],.015,'bamboo',12);
 dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L.gz,['glass','gems','lenses','crate'].slice(0,n));}
/* textiles.spinning_wheel */
function spinWheel(k,x,y,z,r,sp){wheelR(k,x,y+r+.1,z,r,sp,'z');legs2(k,x,z,r+.12,.12,y);k.box(r*2+.36,.04,.14,RW(k,'darkwood','wood','darkwood'),x+.1,y+.1,z);k.rod(.008,.14,'darkwood',x+r+.14,y+r+.1,z,'x');k.cyl(.02,.035,.06,'fibre',x+r+.22,y+r+.07,z,8);k.cyl(.008,.008,.5,'darkwood',x+r+.3,y,z+.08,6);k.cyl(.03,.05,.14,'fibre',x+r+.3,y+.38,z+.08,8);}
function spinning(k,n,W,D){
 if(n<=2){const r=n===1?.2:.3,x=n===1?-.5:-.35,z=n===1?0:-.4;spinWheel(k,x,0,z,r,2.5);k.cyl(.12,.1,.3,RW(k,'darkwood','wood','wood'),x-.05,0,z+.35,segN(k));
  if(n===1){k.defer('fibre');k.defer('spools');dress(k,.9,.4,x,z,1,W,D);return;}goods(k,W,.62,['fibre','spools','fibre']);dress(k,1.2,.5,x,z,2,W,D);return;}
 const L=lay(n,W,D),top=base(k,L.Lb,L.Dd,L.cx,L.zc,n),r=n===5?.3:.32,fw=L.Lb*.62,fx=L.cx-L.Lb*.15,ns=[0,0,0,6,8,10][n];
 for(const s of[-1,1])frame(k,fx+s*fw/2,L.zc,.5,.72,top,'z');k.box(fw,.04,.06,RW(k,'darkwood','darkwood','darkwood'),fx,top+.46,L.zc);k.box(fw,.03,.05,'darkwood',fx,top+.24,L.zc+.18);
 for(let i=0;i<ns;i++){const sx=fx-fw*.42+i*fw*.84/(ns-1);k.cyl(.006,.006,.2,'darkwood',sx,top+.5,L.zc,5);k.cyl(.018,.03,.06,'fibre',sx,top+.53,L.zc,6);k.beam([sx,top+.6,L.zc],[sx,top+.27,L.zc+.18],.003,'fibre');}
 const dg=k.grp(fx,top+.36,L.zc-.12);k.into(dg,()=>k.rod(.04,fw*.9,RW(k,'wood','copper','wood'),0,0,0,'x'));k.spin(dg,'x',3);
 const wx=L.cx+L.Lb*.34,wy=.93-r;wheelR(k,wx,wy,L.zc,r,2);legs2(k,wx,L.zc,wy,.14,top);k.beam([wx,wy,L.zc-.08],[fx+fw*.45,top+.36,L.zc-.12],.012,'leather');
 dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L.gz,n>=4?['fibre','fibre','spools','spools','crate']:['fibre','spools','crate']);}
/* textiles.loom */
function loom(k,n,W,D){const lw=[0,.8,1.2,1.75,2.3,2.6][n];let x=n===1?-.3:0,z=n===1?0:-.35,y=0,L=null;if(n>=3){L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);x=L.cx-(n===5?.35:.1);z=L.zc;}
 for(const s of[-1,1])frame(k,x+s*lw/2,z,.56,.88,y,'z');k.box(lw,.05,.05,'darkwood',x,.8,z);k.rod(.03,lw,'darkwood',x,y+.56,z-.24,'x');k.rod(.03,lw,'darkwood',x,y+.48,z+.2,'x');k.rod(.045,lw*.9,'redcloth',x,y+.3,z+.24,'x');
 const nw=Math.round(lw*12);for(let i=0;i<nw;i++){const xi=x-lw*.43+i*(lw*.86)/(nw-1);k.beam([xi,y+.56,z-.24],[xi,y+.5,z+.02],.005,'fibre');}
 k.box(lw*.86,.008,.2,'redcloth',x,y+.49,z+.11);k.box(lw*.9,.05,.03,'darkwood',x,y+.48,z+.02);if(n>=2)k.box(lw*.86,.14,.012,'darkwood',x,y+.56,z-.08);if(n>=4){k.box(lw*.86,.14,.012,'darkwood',x,y+.56,z-.14);k.box(lw*.9,.03,.3,'darkwood',x,.72,z-.1);}
 k.box(.12,.02,.03,'brass',x-lw*.2,y+.51,z+.04);if(k.race==='aliens')k.sprite('holo|WEAVE',k.col('rune'),x+lw*.3,y+.72,z+.15,.2,.15,{normal:true});
 if(n===5){wheelR(k,x+lw/2+.32,y+.45,z,.24,3);legs2(k,x+lw/2+.32,z,.45,.12,y);}
 if(n===1){k.defer('spools');k.defer('bolts');return;}if(L)dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L?L.gz:.62,n>=4?['spools','bolts','bolts','fibre']:['spools','bolts','fibre']);}
/* textiles.sewing_table */
function sewing(k,n,W,D){let x,z,bw,t,y=0,L=null;const fc=['redcloth','bluecloth','goldcloth'];
 if(n<=2){const h=hand(n);x=h.x;z=h.z;bw=h.w;t=bench(k,h.w,h.d,x,z);}else{L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);bw=L.Lb*.55;x=L.cx-L.Lb*.15;z=L.zc+.1;t=bench(k,bw,.6,x,z,.45,y);}
 k.box(bw*.35,.006,.3,'redcloth',x-bw*.15,t,z);k.box(bw*.25,.006,.26,'bluecloth',x+bw*.2,t,z-.05).rotation.y=.3;['#a8322a','#2f5d8a','#e8e0c8'].forEach((c,i)=>k.prop('spool',x+bw*.38-i*.07,t,z+.15,.07,{c}));k.prop('tongs',x-bw*.4,t,z+.12,.1);
 const nf=[0,1,1,2,2,3][n];
 if(n===1){dressForm(k,.62,0,.05,'bluecloth');k.defer('bolts');return;}
 if(n===2){for(let i=0;i<nf;i++)dressForm(k,.55+i*.3,0,.35,fc[i]);goods(k,1.2,.62,['bolts','spools']);return;}
 const rx=L.cx+L.Lb*.3;frame(k,rx,L.zc-.05,.6,.86,y,'z');for(let i=0;i<3;i++)k.box(.01,.38,.18,fc[i],rx,.4,L.zc-.25+i*.2);
 for(let i=0;i<nf;i++)dressForm(k,L.cx-L.Lb*.35+i*.32,y,L.zc+L.Dd/2-.2,fc[i%3]);
 if(n>=4){const mx=L.cx+L.Lb*.12,mz=L.zc+.35;k.box(.34,.4,.24,RW(k,'darkwood','wood','darkwood'),mx,y,mz);k.box(.22,.08,.06,'darkmetal',mx,y+.4,mz);k.box(.05,.12,.06,'darkmetal',mx+.1,y+.4,mz);wheelR(k,mx+.19,y+.48,mz,.08,6);}
 dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L.gz,['bolts','spools','bolts','crate'].slice(0,n));}
/* kitchen.millstone */
function millstone(k,n,W,D){const r=[0,.16,.25,.34,.4,.46][n];let x=n===1?-.35:-.2,z=n===1?0:-.35,y=0,L=null;
 if(n>=3){L=lay(n,W,D,1.0);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);x=L.cx;z=L.zc;}const sh=shapeT(k),th=n>=3?.22:.28;
 k.slab(sh,2*r+.16,2*r+.16,th,RW(k,'wood','wood','wood'),x,y,z,{bevel:.015});if(k.race==='kaijin')k.slab('pent',2*r+.21,2*r+.21,.026,'darkwood',x,y+th-.018,z);const ty=y+th+(k.race==='kaijin'?.008:0);
 k.cyl(r,r,.06,'stone',x,ty,z,16);const g=k.grp(x,ty+.06,z);k.into(g,()=>{k.cyl(r,r,.07,'stone',0,0,0,16);k.cyl(r*.15,r*.15,.072,'soot',0,0,0,8);if(n<=2)k.cyl(.012,.012,.18,'darkwood',r*.7,.07,0,6);});k.spin(g,'y',1.6);
 k.cyl(r*.55,r*.15,.14,RW(k,'darkwood','wood','wood'),x,ty+.17,z,segN(k));for(const s of[-1,1])k.box(.035,.31,.035,RW(k,'darkwood','darkwood','wood'),x+s*(r*.6),ty,z-r*.4);k.box(r*1.3,.03,.03,'darkwood',x,ty+.29,z-r*.4);
 k.box(.12,.04,.2,'darkwood',x,ty-.06,z+r+.12);k.sph(.12,'flour',x,0,z+r+.22,{tl:PI/2}).scale.y=.4;k.emit({type:'dust',color:'#f4ecdc',normal:true,x,y:ty,z:z+r+.15,n:8,life:1,vel:[0,.05,.1],spread:.06,drift:.2,g:.2,size:[.03,.06],opacity:.8});
 if(L){const cy=driveWheel(k,L.mx,L.zc,n===5?.42:.38);gear3D(k,x+r+.1,ty+.1,z,.08,-3,'z');k.beam([L.mx-.3,cy,z+.12],[x+r+.12,ty+.1,z+.05],.03,'darkwood');dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L.gz,['sacks','sacks','crate','sacks'].slice(0,n));return;}
 if(n===1){k.defer('sacks');return;}goods(k,W,.62,['sacks','sacks']);dress(k,2*r+.2,2*r+.2,x,z,2,W,D);}
/* kitchen.oven */
const OV=[0,[.75,.7,.55],[1.0,.9,.62],[1.5,1.0,.7],[2.0,1.05,.76],[2.4,1.4,.82]];
function oven(k,n,W,D){const [w,d,h]=OV[n],ox=n===1?-.5:n===2?-.4:-W/2+.1+w/2,oz=D===1?0:-D/2+d/2+.1;furnace(k,w,d,h,ox,oz,{mouths:[0,1,1,2,2,3][n],chim:n>=4?2:1,dome:true});
 const px=ox-w/2-.06;if(n>=2){k.box(.05,.82,.05,'darkwood',px,0,oz+d/2-.1);k.prop('peel',px,.8,oz+d/2-.08,.45,{hang:1});}
 const tx=n===1?.45:ox+w/2+.42,tz=n===1?0:oz,t=bench(k,n===1?.5:.7,.45,tx,tz,.45);k.sph(.08,'flour',tx-.05,t,tz,{tl:PI/2}).scale.y=.5;k.prop('bread',tx+.12,t,tz+.05,.07);
 if(n===1)return;dress(k,w,d,ox,oz,n,W,D);goods(k,W,(oz+d/2+D/2)/2,n>=3?['sacks','bread','coal','bread','sacks'].slice(0,n):['sacks','bread','coal']);}
/* kitchen.vats */
function vats(k,n,W,D){const r=[0,.28,.36,.42,.48,.58][n],h=[0,.5,.58,.62,.66,.7][n];let x=n===1?-.45:-.35,z=n===1?0:-D/2+r+.15,y=0,L=null;
 if(n>=3){L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);x=L.cx-L.Lb*.2;z=L.zc;}
 vessel(k,r,h,x,y,z,'wine');k.rod(.015,.1,'brass',x,y+.08,z+r+.04,'z');k.prop('mug',x,y,z+r+.12,.07);
 if(n>=2){const lx=x+r+.12;for(const s of[-1,1])k.box(.025,h+.05,.025,'darkwood',lx,y,z+s*.1);for(let i=1;i<5;i++)k.box(.02,.02,.2,'darkwood',lx,y+i*h/5,z);}
 if(n>=4){const g=k.grp(x,y+h-.04,z);k.into(g,()=>{k.rod(.012,.08,'darkwood',0,0,0,'y');for(let i=0;i<2;i++)k.box(r*1.4,.012,.03,'darkwood',0,.03,0).rotation.y=i*PI/2;});k.spin(g,'y',1.2);}
 if(L){const px=L.cx+L.Lb*.25,pz=L.zc;frame(k,px,pz,.5,.8,y,'z');k.cyl(.14,.14,.2,'fibre',px,y,pz,10);k.cyl(.03,.03,.5,'metal',px,y+.25,pz,8);k.box(.4,.03,.03,'darkwood',px,y+.55,pz);for(let i=0;i<3;i++)k.prop('bottle',px+.3+i*.09,y,pz+.25,.13,{c:'#5a1424'});
  dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L.gz,['berries','barrel','rack','berries','barrel'].slice(0,n));return;}
 if(n===1){k.defer('berries');k.defer('barrel');return;}goods(k,W,.62,['berries','barrel','rack']);dress(k,2*r,2*r,x,z,2,W,D);}
/* smelter.bloomery */
const BL=[0,[.5,.5,.72],[.62,.6,.78],[.8,.75,.82],[1.0,.85,.86],[1.2,1.1,.9]];
function bloomery(k,n,W,D){const [w,d,h]=BL[n],bx=n===1?-.55:n===2?-.45:-W/2+.2+w/2,bz=D===1?0:-D/2+d/2+.15;furnace(k,w,d,h*.78,bx,bz,{mouths:1,chim:1,cr:w*.22,cTop:h});
 blower(k,bx+w/2+.38,bz,bx+w/2);for(let i=0;i<5;i++){const s=k.lump(.04,i%2?'darkstone':'soot',bx-w/2+.05+hash(i)*.15,.03,bz+d/2+.08+hash(i*3)*.1);}k.act(k.lump(.035,'molten',bx,.04,bz+d/2+.1));
 if(n===1){k.defer('ore');return;}dress(k,w,d,bx,bz,n,W,D);goods(k,W,(bz+d/2+D/2)/2+.05,['ore','coal','ingots','ore','coal'].slice(0,n));}
/* smelter.crucible */
function crucible(k,n,W,D){const w=[0,.6,.75,1.0,1.2,1.4][n],d=[0,.55,.65,.8,.85,1.1][n],cx=n===1?-.55:-W/2+.15+w/2,cz=D===1?0:-D/2+d/2+.12;const f=furnace(k,w,d,.5,cx,cz,{mouths:1,chim:n>=3?1:0});
 const cr=.1+n*.025;k.cyl(cr,cr*.75,.18,'clay',cx,f.top,cz,12);k.act(k.cyl(cr*.9,cr*.9,.01,'molten',cx,f.top+.16,cz,12));k.sprite('glow',k.col('fire'),cx,f.top+.2,cz,.4,.4,{opacity:.6,flicker:.3});
 const nm=[0,2,3,4,5,6][n],x0=cx+w/2,x1=n===1?.9:W/2-.12,cl=x1-x0;k.box(cl,.05,.1,'darkstone',(x0+x1)/2,0,cz+d*.25);k.act(k.box(cl*.6,.01,.05,'molten',x0+cl*.3,.05,cz+d*.25));
 for(let i=0;i<nm;i++){const mx=x0+.12+i*(cl-.2)/Math.max(1,nm-1);k.box(.12,.05,.08,'darkmetal',mx,0,cz+d*.25+.12);k.act(k.box(.09,.006,.05,'molten',mx,.05,cz+d*.25+.12));}
 if(n>=3){frame(k,cx,cz,d-.12,.92,0,'z');k.box(.012,.92-f.top-.24,.012,'darkmetal',cx,f.top+.2,cz);}
 if(n===1)return;dress(k,w,d,cx,cz,n,W,D);goods(k,W,(cz+d/2+D/2)/2+.08,['ingots','coal','ingots','ore','ingots'].slice(0,n+1>5?5:n+1));}

/* ======================= remaining stations, part 3 ======================= */
function pylon(k,x,y,z,h=.35){if(k.race==='aliens'){k.slab('stadium',.1,.12,h,'wood',x,y,z,{bevel:.03});k.act(k.sph(.04,'aether',x,y+h+.03,z,{ws:8,hs:6}));}else if(k.race==='kaijin'){k.cyl(.05,.07,h,'brick',x,y,z,5);k.sph(.05,'pearl',x,y+h+.04,z,{ws:8,hs:6});}else{k.cyl(.05,.07,h,'stone',x,y,z,8);k.prop('crystal',x,y+h,z,.14,{c:'#7fe6ff',glow:'#7fe6ff'});}k.sprite('glow',k.col('aether'),x,y+h+.05,z,.25,.25,{opacity:.6,flicker:.2});}
/* smelter.aether_furnace */
function aetherf(k,n,W,D){const w=[0,.55,.7,.9,1.1,1.3][n],d=w*.9;let x=n===1?-.5:-.4,z=D===1?0:-D/2+d/2+.18,y=0,L=null;if(n>=3){L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);x=L.cx-L.Lb*.25;z=L.zc;}
 const f=furnace(k,w,d,.6-y*.5,x,z,{mouths:0,chim:1,ls:'aether',y0:y,cTop:.92,smoke:k.race!=='dwarves'});const wy=y+.28,wz=z+d/2+.02;
 k.sph(.12,'glass',x,wy,wz,{ws:12,hs:8});k.act(k.sph(.075,'aether',x,wy,wz,{ws:10,hs:7}));k.sprite('glow',k.col('aether'),x,wy,wz+.1,.5,.5,{opacity:.8,flicker:.3});k.tor(.13,.02,'brass',x,wy,wz);
 if(k.race==='aliens'){const g=k.grp(x,wy,wz);k.into(g,()=>{k.tor(.17,.012,'copper',0,0,0,TAU,20).rotation.y=.6;k.tor(.19,.012,'copper',0,0,0,TAU,20).rotation.x=.9;});k.spin(g,'y',3);}
 else if(k.race==='dwarves')for(let i=0;i<4;i++)k.sprite('rune'+i,k.col('rune'),x+(i-1.5)*w*.22,y+.48,z+d/2,.07,.07);else{k.prop('coral',x-w/2-.05,y,z+d/2,.2);fume(k,x+w*.2,y+.55,z,.6);}
 const nc=n,px0=x+w/2+.25,px1=n===1?.9:(L?L.cx+L.Lb/2-.15:W/2-.15);for(let i=0;i<nc;i++){const px=nc===1?(px0+px1)/2:px0+i*(px1-px0)/(nc-1),pz=z+(i%2?.18:-.15);pylon(k,px,y,pz);k.tube([[x+w/2-.05,y+.3,z],[(x+w/2+px)/2,y+.5,(z+pz)/2],[px,y+.38,pz]],.02,'darkmetal',16);k.act(k.tube([[x+w/2-.05,y+.31,z],[(x+w/2+px)/2,y+.51,(z+pz)/2],[px,y+.39,pz]],.009,'aether',16));}
 if(L)dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);if(n>=2)goods(k,W,L?L.gz:.65,['crystals','ingots','coal','crystals','ingots'].slice(0,Math.min(5,n+1)));}
/* forge.anvil */
function anvilSt(k,n,W,D){const s=[0,.8,1,1.1,1.2,1.3][n];let ax=n===1?.2:.15,az=n===1?0:-.25,y=0,L=null;if(n>=3){L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);ax=L.cx-L.Lb*.05;az=L.zc+.12;}
 const at=anvil(k,ax,y,az,s);k.emit({type:'spark',color:'#ffc25a',x:ax,y:at+.02,z:az,n:14,life:.6,vel:[0,.6,.1],spread:.05,drift:1.2,g:2.4,size:[.03,.012]});
 const hw=.55*Math.min(1.3,s),hx=ax-.3*s-hw/2-.12;furnace(k,hw,.5,.48,hx,az-.08,{mouths:1,chim:1,y0:y,cTop:Math.min(.92,y+.7)});
 if(n>=2)vessel(k,.12,.26,ax+.45*s,y,az,'water',{stone:true});
 if(n>=4){const tx=L.cx+L.Lb*.3,tz=L.zc+.05;k.box(.24,.12,.16,'darkmetal',tx,y,tz);k.box(.08,.55,.1,RW(k,'darkwood','wood','wood'),tx+.45,y,tz);k.beam([tx-.02,y+.32,tz],[tx+.5,y+.5,tz],.06,'darkwood');k.box(.12,.14,.12,'darkmetal',tx-.06,y+.22,tz);gear3D(k,tx+.62,y+.35,tz+.1,.12,3,'z');}
 toolRail(k,ax-.1,(L?L.zc-L.Dd/2+.12:n===1?az-.4:az-.58),Math.min(1.2,.7*s),['tongs','hammer','tongs','hammer'],y);
 if(n===1){k.defer('ingots');return;}if(L)dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L?L.gz:.62,['ingots','weapons','coal','tools','weapons'].slice(0,Math.min(5,n+1)));}
/* forge.rolling_mill */
function rolling(k,n,W,D){const rr=[0,.07,.09,.11,.13,.15][n],rl=[0,.3,.36,.44,.52,.6][n];let x=n===1?-.35:-.2,z=n===1?0:-.3,y=0,L=null;
 if(n>=3){L=lay(n,W,D,1.0);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);x=L.cx-L.Lb*.15;z=L.zc;}const hs=RW(k,'darkmetal','wood','wood'),y1=y+.3;
 for(const s of[-1,1]){if(k.race==='aliens')k.slab('stadium',.14,.18,.62,hs,x,y,z+s*(rl/2+.08),{bevel:.04});else if(k.race==='kaijin'){k.slab('pent',.16,.18,.62,hs,x,y,z+s*(rl/2+.08));k.slab('pent',.21,.23,.026,'darkwood',x,y+.6,z+s*(rl/2+.08));}else k.slab('oct',.16,.18,.62,hs,x,y,z+s*(rl/2+.08),{bevel:.01});
  k.cyl(.03,.03,.12,'brass',x,y+.62,z+s*(rl/2+.08),10);k.tor(.06,.01,'brass',x,y+.74,z+s*(rl/2+.08)).rotation.x=PI/2;}
 for(const [yy,sp] of [[y1,4],[y1+2*rr+.006,-4]]){const g=k.grp(x,yy,z);k.into(g,()=>k.rod(rr,rl+.1,'iron',0,0,0,'z'));k.spin(g,'z',sp);}
 const gy=y1+rr;for(const s of[-1,1])k.box(.4,.04,rl*.8,RW(k,'darkwood','wood','darkwood'),x+s*(rr+.22),gy-.04,z);k.box(.3,.02,rl*.6,'iron',x-rr-.2,gy,z);k.box(.34,.008,rl*.6,'iron',x+rr+.22,gy,z);
 if(L){const cy=driveWheel(k,L.mx,L.zc,n===5?.42:.38);k.beam([L.mx,cy,z+.12],[x,y1,z+rl/2+.1],.025,'leather');
  if(n>=4){const wx=L.cx+L.Lb*.28,t=bench(k,.7,.45,wx,L.zc+.05,.45,y);const g=k.grp(wx+.15,t,L.zc+.05);k.into(g,()=>{k.cyl(.1,.1,.14,'darkmetal',0,0,0,12);for(let i=0;i<3;i++)k.tor(.1,.012,'copper',0,.03+i*.04,0,TAU,16).rotation.x=PI/2;});k.spin(g,'y',2);k.box(.08,.06,.04,'darkmetal',wx-.2,t,L.zc+.05);}
  dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L.gz,['ingots','plates','coils','coal','plates'].slice(0,n));return;}
 if(n===1){k.defer('plates');k.defer('coils');return;}goods(k,W,.62,['ingots','plates','coils']);}
/* artificer.tinker_bench */
function tinker(k,n,W,D){let x,z,bw,t,y=0,L=null;if(n<=2){const h=hand(n);x=h.x;z=h.z;bw=h.w;t=bench(k,h.w,h.d,x,z);}else{L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);bw=L.Lb*.62;x=L.cx-L.Lb*.12;z=L.zc+.06;t=bench(k,bw,.55,x,z,.45,y);}
 ['gear','gear','gear'].forEach((g,i)=>k.prop(g,x-bw*.3+i*.1,t,z+.12,.06+i*.015));k.prop('vial',x-bw*.05,t,z+.05,.08,{c:LQ[3]});
 const mx=x+bw*.25;k.box(.03,.3,.03,'brass',mx,t,z-.18);k.beam([mx,t+.3,z-.18],[mx-.12,t+.24,z],.015,'brass');k.tor(.05,.008,'brass',mx-.13,t+.22,z+.02).rotation.x=PI/2;k.cyl(.045,.045,.004,'glass',mx-.13,t+.22,z+.02,12).rotation.x=PI/2;
 if(k.race==='aliens')k.sprite('holo|ASSY',k.col('rune'),x-bw*.3,t+.25,z-.1,.18,.13,{normal:true});else{k.prop('candle',x-bw*.42,t,z-.15,.09);k.sprite('flame',k.col('fire'),x-bw*.42,t+.11,z-.15,.03,.06,{flicker:1,active:false});}
 if(n>=3){k.box(bw*.55,Math.min(.36,.92-t),.03,RW(k,'darkwood','wood','darkwood'),x,t,z-.26);[[-.18,.09,3],[0,.07,-4],[.16,.1,2.5]].forEach(([o,r,sp],i)=>gear3D(k,x+o*bw,t+.17+(i%2)*.05,z-.22,r,sp,'z'));}
 if(n===5){const g=k.grp(L.cx+L.Lb*.34,y,L.zc);k.cyl(.06,.08,.3,'brass',L.cx+L.Lb*.34,y,L.zc,10);k.cur=g;k.sph(.06,'gold',0,.38,0);for(let i=0;i<3;i++){const a=i*2.1,r=.12+i*.06;k.rod(.004,r,'brass',Math.cos(a)*r/2,.38,Math.sin(a)*r/2,'x').rotation.y=-a;k.sph(.025,i?'silver':'copper',Math.cos(a)*r,.38,Math.sin(a)*r);}k.cur=k.root;k.spin(g,'y',.6);}
 if(n===1){k.defer('cogs');k.defer('crate');return;}if(L)dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L?L.gz:.62,['cogs','ingots','crate','lenses','cogs'].slice(0,Math.min(5,n+1)));}
/* artificer.assembly_frame */
function assembly(k,n,W,D){const gw=[0,.9,1.3,1.9,2.6,3.0][n],s=[0,.6,.8,1,1.15,1.3][n];let x=n===1?-.3:0,z=n===1?0:-.3,y=0,L=null;if(n>=3){L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);x=L.cx;z=L.zc;}
 for(const q of[-1,1])frame(k,x+q*gw/2,z,.6,.92,y,'z');k.box(gw,.06,.08,RW(k,'brass','darkwood','darkwood'),x,.84,z);const tx=x+gw*.08;k.box(.14,.06,.12,'darkmetal',tx,.78,z);k.box(.012,.78-(y+.12+.3*s),.012,'darkmetal',tx,y+.12+.3*s,z);
 k.box(.36*s,.1,.3*s,RW(k,'darkwood','wood','darkwood'),tx,y,z);const ey=y+.1;k.box(.3*s,.22*s,.22*s,'darkmetal',tx,ey,z);for(let i=0;i<3;i++)k.cyl(.035*s,.035*s,.1*s,'iron',tx-.08*s+i*.08*s,ey+.22*s,z,8);wheelR(k,tx+.2*s,ey+.11*s,z,.08*s,4);k.act(k.sph(.04*s,'aether',tx,ey+.11*s,z+.12*s,{ws:8,hs:6}));k.sprite('glow',k.col('aether'),tx,ey+.11*s,z+.15*s,.3*s,.3*s,{opacity:.7,flicker:.3});
 if(n>=4){const px=x+gw/2-.25,pz=z+.3;pylon(k,px,y,pz,.3);k.act(k.tube([[tx+.1,ey+.1,z+.1],[(tx+px)/2,y+.06,(z+pz)/2+.1],[px,y+.2,pz]],.012,'aether',16));}
 if(n===5){const wx=L.cx-L.Lb*.32,wz=L.zc+.55;k.box(.7,.06,.32,'darkwood',wx,y+.1,wz);for(const a of[-1,1])for(const b of[-1,1])k.cyl(.09,.09,.05,'darkwood',wx+a*.28,y+.1,wz+b*.18,12).rotation.x=PI/2;k.box(.25,.2,.25,'darkmetal',wx+.15,y+.16,wz);}
 if(n===1){k.defer('plates');k.defer('cogs');return;}if(L)dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L?L.gz:.62,['plates','cogs','ingots','plates','coils'].slice(0,Math.min(5,n+1)));}
/* alchemy.mortar */
function mortarSt(k,n,W,D){const r=[0,.17,.22,.27,.3,.34][n];let x=n===1?-.45:-.3,z=n===1?0:-.3,y=0,L=null;if(n>=3){L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);x=L.cx-L.Lb*.15;z=L.zc+.05;}
 const ph=n>=3?.2:.28;k.slab(shapeT(k),r*1.5,r*1.5,ph,RW(k,'darkstone','wood','brick'),x,y,z,{bevel:.012});const by=y+ph;
 const pts=[[0,0],[r*.7,0],[r,r*.25],[r*1.05,r*.85],[r*.85,r*.85],[r*.72,r*.42],[0,r*.36]].map(p=>new THREE.Vector2(p[0],p[1]));k.mesh(new THREE.LatheGeometry(pts,segN(k)),RW(k,'stone','wood','shell'),x,by,z);
 k.act(k.cyl(r*.7,r*.7,.01,'aether',x,by+r*.38,z,segN(k)));k.sprite('glow',k.col('aether'),x,by+r*.5,z,r*2.4,r*2.4,{opacity:.6,flicker:.3});
 const g=k.grp(x,by+r*.4,z);k.into(g,()=>{k.beam([r*.35,.02,0],[r*.1,r*.85,0],.035,RW(k,'stone','wood','pearl'));if(n>=3){k.box(.03,.03,.03,'brass',r*.1,r*.85,0);k.beam([r*.1,r*.85,0],[0,r*.85+.04,0],.025,'brass');}});k.spin(g,'y',1.5);
 if(n>=3){k.cyl(.02,.02,r*.85+.08,'brass',x,by+r*.4,z,8);}
 k.emit({type:'dust',color:k.col('aether'),x,y:by+r*.45,z,n:8,life:1.2,vel:[0,.15,0],spread:r,drift:.1,size:[.02,.04],opacity:.9});
 if(n>=2){const sx=L?L.cx+L.Lb*.2:.45,sz=L?L.zc-L.Dd/2+.2:z-.45;shelf(k,sx,y,sz,L?L.Lb*.45:.8,RW(k,'darkwood','wood','darkwood'),[['jar',.1,LQ[2]],['jar',.09,LQ[4]],['crystal',.1,'#c9a0ff'],['jar',.1,LQ[1]]]);}
 if(n===1){k.defer('glowcaps');k.defer('crystals');return;}if(L)dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L?L.gz:.62,['glowcaps','crystals','jars','glowcaps','crystals'].slice(0,Math.min(5,n+1)));}
/* alchemy.attunement_circle / academy */
function attune(k,n,W,D){const rx=[0,.7,.75,1.15,1.6,1.65][n],rz=[0,.36,.7,.7,.72,1.2][n],cz=0;let y=0;
 if(k.race==='dwarves'){k.slab('oct',rx*2+.1,rz*2+.1,.05,'stone',0,0,cz,{bevel:.01});y=.05;}else if(k.race==='aliens')y=hover(k,'circle',rx*2+.1,rz*2+.1,0,cz);else y=dais(k,rx*2+.15,rz*2+.15,0,cz,1);
 k.act(k.band('circle',rx*1.3,rz*1.3,.008,'rune',0,y,cz,.025));k.act(k.band('circle',rx*.8,rz*.8,.008,'rune',0,y,cz,.015));
 const ns=[0,4,5,6,7,8][n];for(let i=0;i<ns;i++){const a=i*TAU/ns+PI/2,sx=Math.cos(a)*rx*.86,sz=cz+Math.sin(a)*rz*.86,h=.38+n*.05;
  if(k.race==='aliens'){k.slab('stadium',.08,.11,h,'wood',sx,y,sz,{bevel:.03});k.act(k.sph(.03,'aether',sx,y+h+.03,sz,{ws:8,hs:6}));}else{k.cyl(.05,.075,h,RW(k,'stone','wood','brick'),sx,y,sz,segN(k));if(k.race==='kaijin')k.sph(.045,'pearl',sx,y+h+.03,sz,{ws:8,hs:6});else k.sprite('rune'+(i%4),k.col('rune'),sx,y+h*.6,sz+.06,.07,.07);}}
 k.cyl(.08,.1,.16,RW(k,'stone','darkmetal','brick'),0,y,cz,segN(k));const g=k.grp(0,y+.42+n*.02,cz);k.into(g,()=>{const m=k.mesh(new THREE.OctahedronGeometry(.1+n*.015),'crystalm',0,0,0);m.scale.y=1.6;});k.spin(g,'y',1.2);k.sprite('glow',k.col('aether'),0,y+.42+n*.02,cz,.7,.7,{opacity:.7,flicker:.3});
 k.emit({type:'dust',color:k.col('aether'),x:0,y:y+.1,z:cz,n:12,life:2,vel:[0,.2,0],spread:rx*.8,drift:.05,size:[.02,.04],opacity:.9});k.light(0,y+.5,cz+.3,k.col('aether'),1.1,2.5);dress(k,rx*2,rz*2,0,cz,n,W,D);}
/* alchemy.athanor */
function athanor(k,n,W,D){const w=[0,.45,.55,.7,.85,1.0][n];let x=n===1?-.45:-.35,z=D===1?0:-D/2+w/2+.25,y=0,L=null;if(n>=3){L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);x=L.cx-L.Lb*.15;z=L.zc;}
 const f=furnace(k,w,w,.5,x,z,{mouths:1,chim:0,y0:y});const er=[0,.08,.09,.1,.11,.12][n],ey=Math.min(f.top+.06+er,.9-er);k.cyl(.04,.06,ey-er-f.top+.02,'brass',x,f.top-.01,z,10);k.sph(er,'glass',x,ey,z,{ws:12,hs:9});k.act(k.sph(er*.7,'gold',x,ey,z,{ws:10,hs:7}));k.sprite('glow',k.col('aether'),x,ey,z,er*6,er*6,{opacity:.6,flicker:.25});
 k.act(k.band('circle',w+.3,w+.3,.008,'rune',x,y,z,.02));coalBin(k,x+w/2+.25,z+.1,.7);
 if(n>=4){for(const s of[-1,1]){k.box(.2,.25,.2,'brick',x+s*(w/2+.15),y,z-.2);k.prop('flask',x+s*(w/2+.15),y+.25,z-.2,.12,{c:LQ[s>0?3:2]});}}
 if(n===1){k.defer('ingots');return;}if(L)dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L?L.gz:.62,['ingots','rack','coal','gold','rack'].slice(0,Math.min(5,n+1)));}
/* scriptorium.paper_vat */
function papervat(k,n,W,D){const r=[0,.24,.3,.36,.4,.45][n];let x=-.55,z=n===1?0:-.4,y=0,L=null,x1=n===1?.9:.9;if(n>=3){L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);x=L.cx-L.Lb/2+r+.15;z=L.zc;x1=L.cx+L.Lb/2-.12;}
 vessel(k,r,.42,x,y,z,'pulp',{stone:k.race==='dwarves'});k.box(r*1.1,.015,r*.8,'darkwood',x+.05,y+.43,z);k.box(r*.9,.005,r*.6,'fibre',x+.05,y+.442,z);
 const lx0=x+r+.22,ll=x1-lx0,lc=(lx0+x1)/2;for(const s of[-1,1])k.box(.05,.86-y,.05,RW(k,'darkwood','wood','wood'),lc+s*ll/2,y,z);k.box(ll,.012,.012,'rope',lc,.8,z);
 const nsh=Math.max(2,Math.round(ll/.26));for(let i=0;i<nsh;i++)k.box(.2,.22,.004,'parchment',lx0+.15+i*(ll-.3)/(nsh-1),.57,z);
 if(n>=3){const sx=lc,sz=z+.35;k.box(.6,.12,.2,RW(k,'stone','wood','darkwood'),sx,y,sz);const g=k.grp(sx,y+.5,sz-.08);k.into(g,()=>{k.rod(.03,.6,'darkwood',0,0,0,'x');for(let i=0;i<3;i++)k.box(.04,.06,.06,'darkwood',-.2+i*.2,.04,0).rotation.x=i;});k.spin(g,'x',3);for(let i=0;i<3;i++)k.box(.05,.38,.05,'darkwood',sx-.2+i*.2,y+.12,sz);for(const s of[-1,1])k.box(.05,.56,.05,'darkwood',sx+s*.34,y,sz-.08);}
 if(n===1){return;}if(L)dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L?L.gz:.62,['paper','paper','logs','fibre','paper'].slice(0,Math.min(5,n+1)));}
/* scriptorium.colour_mill */
function colourmill(k,n,W,D){const PC=['#c0442c','#2a5aa8','#e0a030','#3e8f55','#6a52c8'];
 if(n<=2){const h=hand(n),t=bench(k,h.w,h.d,h.x,h.z);k.box(h.w*.4,.04,h.d*.6,'stone',h.x-h.w*.15,t,h.z);const g=k.grp(h.x-h.w*.15,t+.04,h.z);k.into(g,()=>{k.cyl(.06,.07,.07,'stone',.06,0,0,10);k.rod(.01,.1,'darkwood',.06,.12,0,'y');});k.spin(g,'y',2);
  k.box(.12,.003,.1,'redcloth',h.x-h.w*.22,t+.04,h.z+.05);PC.slice(0,n+2).forEach((c,i)=>k.prop('pot',h.x+h.w*.15+i*.08,t,h.z-.05+(i%2)*.1,.09,{c}));
  if(n===1){k.defer('berries');k.defer('basket');return;}goods(k,W,.62,['berries','basket','pots']);dress(k,h.w,h.d,h.x,h.z,2,W,D);return;}
 const L=lay(n,W,D),top=base(k,L.Lb,L.Dd,L.cx,L.zc,n),rr=[0,0,0,.45,.55,.62][n],x=L.cx-L.Lb*.15,z=L.zc,sh=shapeT(k);
 k.slab(sh,rr*2,rr*2,.14,'stone',x,top,z,{hole:[rr*1.3,rr*1.3]});k.slab('circle',rr*1.9,rr*1.9,.02,'redcloth',x,top+.06,z,{hole:[rr*1.35,rr*1.35]});k.cyl(.06,.06,.5,RW(k,'darkwood','wood','wood'),x,top,z,8);
 const g=k.grp(x,top,z);k.into(g,()=>{k.rod(.02,rr*.9,'darkwood',rr*.4,.32,0,'x');k.rod(.17,.08,'stone',rr*.8,.25,0,'x');});k.spin(g,'y',1.2);
 if(n>=4){gear3D(k,x,top+.56,z,.1,2,'y');}shelf(k,L.cx+L.Lb*.25,top,L.zc-L.Dd/2+.2,L.Lb*.35,RW(k,'darkwood','wood','darkwood'),PC.map(c=>['pot',.11,c]));
 dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L.gz,['berries','basket','coal','berries','basket'].slice(0,n));}

/* ======================= remaining stations, part 4 (learning + monuments) ======================= */
Object.assign(GEN,{spines(g,s,r){const C=['#8a2a24','#2a4a7a','#3a6a3a','#7a5a2a','#5a2a6a','#2a2a2a','#a8742a'];let x=0;while(x<s){const w=6+r()*8,h=s*(.6+r()*.4);g.fillStyle='#2a1c12';g.fillRect(x,0,w,s);g.fillStyle=C[Math.floor(r()*C.length)];g.fillRect(x+.5,s-h,w-1,h);g.fillStyle='rgba(240,210,140,.8)';g.fillRect(x+1.5,s-h+6,w-3,2);g.fillRect(x+1.5,s-14,w-3,2);x+=w;}},
 scrolls(g,s,r){g.fillStyle='#1d1616';g.fillRect(0,0,s,s);for(let y=0;y<s;y+=s/4)for(let x=0;x<s;x+=s/4){g.fillStyle='#efe2c0';g.beginPath();g.arc(x+s/8,y+s/8,s/10,0,TAU);g.fill();g.fillStyle='#b8231d';g.beginPath();g.arc(x+s/8,y+s/8,s/30,0,TAU);g.fill();}},
 data(g,s,r){g.fillStyle='#2a2f36';g.fillRect(0,0,s,s);for(let y=4;y<s;y+=16)for(let x=4;x<s;x+=10){g.fillStyle=r()<.7?'#6ff3ff':'#ff7a1a';g.fillRect(x,y,6,10);}}});
Object.assign(SHARED,{spines:{c:'#ffffff',t:'spines',den:2.5,r:.8},scrolls:{c:'#ffffff',t:'scrolls',den:3,r:.8},data:{c:'#ffffff',t:'data',den:3,r:.4}});
/* scriptorium.writing_desk / library.copying_desk */
function desk(k,n,W,D){const R=k.race;let x,z,w,y=0,L=null;if(n<=2){x=n===1?-.3:0;z=n===1?-.15:-.35;w=n===1?.8:1.2;}else{L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);x=L.cx-L.Lb*.12;z=L.zc+.05;w=Math.min(1.8,L.Lb*.5);}
 if(R==='aliens'){k.slab('stadium',w*.5,.22,.5,'darkwood',x,y,z,{bevel:.04});const p=k.slab('stadium',w,.42,.04,'wood',x,y+.5,z,{bevel:.015});p.rotation.x=.35;k.act(k.box(w*.8,.004,.28,'rune',x,y+.54,z)).rotation.x=.35;
  for(let i=0;i<Math.min(3,n);i++)k.sprite('holo|DATA '+(i+1),k.col('rune'),x-w*.3+i*w*.3,y+.75,z-.12,.2,.15,{normal:true});k.slab('stadium',.36,.3,.26,'darkwood',x,y,z+.42,{bevel:.06});k.slab('stadium',.36,.08,.3,'wood',x,y+.26,z+.55,{bevel:.03});}
 else if(R==='kaijin'){const t=bench(k,w,.42,x,z,.4,y);k.box(.36,.04,.32,'redcloth',x,y,z+.42);k.box(.14,.02,.1,'darkstone',x+w*.3,t,z);k.prop('scroll',x-w*.2,t,z,.1);k.prop('inkpot',x+w*.32,t,z+.08,.09);k.prop('lampK',x-w*.5-.05,y,z+.1,.18,{glow:'#ffb070'});}
 else{for(const s of[-1,1])k.slab('oct',.16,.36,.5,'stone',x+s*(w/2-.1),y,z,{bevel:.01});k.box(w,.03,.45,'wood',x,y+.52,z).rotation.x=.3;k.box(w,.04,.06,'wood',x,y+.48,z+.24);k.cyl(.12,.13,.3,'darkwood',x,y,z+.45,8);
  k.prop('candle',x+w*.38,y+.55,z-.2,.1);k.sprite('flame',k.col('fire'),x+w*.38,y+.67,z-.2,.03,.06,{flicker:1,active:false});k.prop('inkpot',x-w*.35,y+.55,z-.18,.09);k.prop('scroll',x,y+.55,z-.05,.1);}
 if(L){shelf(k,L.cx+L.Lb*.26,y,L.zc-L.Dd/2+.2,L.Lb*.38,RW(k,'darkwood','wood','darkwood'),R==='kaijin'?[['scroll',.12],['scroll',.1],['sake',.1]]:R==='aliens'?[['pad',.12],['gem',.06,'#6ff3ff'],['pad',.11]]:[['books',.16],['scroll',.1],['books',.15]]);lampPost(k,L.cx-L.Lb/2+.15,L.fz-.2,y);dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L.gz,['paper','books','paper','books','paper'].slice(0,n));return;}
 if(n===1){k.defer('paper');k.defer('books');return;}goods(k,W,.62,['paper','books']);dress(k,w,.5,x,z,2,W,D);}
/* scriptorium.easel / gallery easel */
function easelSt(k,n,W,D){const R=k.race,cw=[0,.4,.55,.75,.95,1.1][n];let x=n===1?-.3:-.2,z=n===1?0:-.3,y=0,L=null;if(n>=3){L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);x=L.cx-L.Lb*.12;z=L.zc;}const ch=Math.min(cw*.75,.86-y-.22);
 if(R==='kaijin'){const np=[0,2,3,4,5,6][n],pw=cw*1.5/np;for(let i=0;i<np;i++){const px=x-cw*.75+pw*(i+.5),g=k.grp(px,y,z);g.rotation.y=(i%2?.35:-.35);k.into(g,()=>{k.box(pw*.94,ch+.1,.02,'canvasart',0,.05,0);k.box(pw,.03,.03,'darkwood',0,ch+.15,0);k.box(pw,.03,.03,'darkwood',0,.03,0);});}}
 else{k.box(cw,ch,.02,'canvasart',x,y+.22,z+.02).rotation.x=-.1;k.box(cw+.06,.03,.08,RW(k,'darkwood','wood','darkwood'),x,y+.2,z+.04);
  if(R==='aliens'){k.slab('stadium',.1,.1,.22,'darkwood',x,y,z,{bevel:.03});k.act(k.band('round',cw+.04,ch+.04,.012,'rune',x,y+.22+ch/2,z+.035,.012)).rotation.x=PI/2-.1;k.sprite('holo|ART',k.col('rune'),x+cw/2+.1,y+.22+ch,z,.16,.12,{normal:true});}
  else{const top=[x,y+.24+ch+.05,z-.02];for(const [fx,fz] of [[-cw*.4,.18],[cw*.4,.18],[0,-.3]])k.beam([x+fx,y,z+fz],top,.025,'wood');}}
 if(n>=2){const tx=n===2?.6:L.cx+L.Lb*.28,tz=n===2?z:L.zc+.1,t=bench(k,.55,.38,tx,tz,.45,y);['#c0442c','#2a5aa8','#e0a030'].forEach((c,i)=>k.prop('pot',tx-.15+i*.12,t,tz,.08,{c}));k.prop('inkpot',tx+.2,t,tz+.05,.08);}
 if(L){shelf(k,L.cx+L.Lb*.28,y,L.zc-L.Dd/2+.2,L.Lb*.3,RW(k,'darkwood','wood','darkwood'),[['painting',.14],['painting',.12],['pot',.1,'#c0442c']]);dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L.gz,['bolts','planks','crate','bolts','planks'].slice(0,n));return;}
 if(n===1){k.defer('bolts');return;}goods(k,W,.62,['bolts','planks']);}
/* academy.lectern */
function lecternSt(k,n,W,D){const R=k.race,rows=[0,1,1,2,2,3][n],bw=[0,.9,1.3,1.8,2.5,2.8][n];const zb=n===1?-.38:-D/2+.15,zl=n===1?-.1:zb+.4;const bx=n===1?-.55:0;
 const slw=Math.min(bw*.7,n===1?.6:2.2);if(R==='aliens'){k.slab('stadium',slw,.05,.4,'darkwood',bx,.35,zb,{bevel:.02});k.act(k.box(slw*.9,.32,.006,'rune',bx,.39,zb+.03));k.sprite('holo|LESSON',k.col('rune'),bx,.62,zb+.1,.28,.2,{normal:true});}
 else{for(const s of[-1,1])k.box(.05,.85,.05,R==='kaijin'?'wood':'darkwood',bx+s*slw/2,0,zb);k.box(slw,.36,.03,'chalk',bx,.42,zb);k.box(slw+.08,.04,.05,R==='kaijin'?'darkwood':'wood',bx,.8,zb);}
 if(R==='aliens'){k.slab('stadium',.32,.24,.5,'wood',bx,0,zl,{bevel:.06});k.act(k.band('stadium',.34,.26,.012,'rune',bx,.4,zl,.012));}else if(R==='kaijin'){k.slab('trap',.4,.3,.04,'darkwood',bx,.26,zl);for(const s of[-1,1])k.box(.04,.26,.04,'wood',bx+s*.14,0,zl);k.prop('scroll',bx,.3,zl,.08);}else{k.slab('oct',.24,.24,.48,'stone',bx,0,zl,{bevel:.01});k.box(.4,.03,.3,'wood',bx,.5,zl).rotation.x=-.3;k.prop('books',bx,.53,zl,.08);}
 for(let r=0;r<rows;r++){const rz=n===1?.25:zl+.5+r*.45,cw=n===1?1.1:bw;if(R==='aliens'){const nc=Math.max(2,Math.round(cw/.42));for(let i=0;i<nc;i++){const cx=(n===1?.3:0)-cw/2+.2+i*(cw-.4)/(nc-1);k.slab('stadium',.3,.26,.24,'darkwood',cx,0,rz,{bevel:.06});k.slab('stadium',.3,.06,.26,'wood',cx,.24,rz+.12,{bevel:.025});k.act(k.tor(.07,.01,'rune',cx,.52,rz+.12,TAU,12));}}
  else if(R==='kaijin'){const nc=Math.max(2,Math.round(cw/.42));for(let i=0;i<nc;i++){const cx=(n===1?.3:0)-cw/2+.2+i*(cw-.4)/(nc-1);k.box(.3,.03,.28,'redcloth',cx,0,rz+.1);k.slab('trap',.32,.2,.03,'darkwood',cx,.2,rz-.08);for(const s of[-1,1])k.box(.03,.2,.03,'wood',cx+s*.12,0,rz-.08);}}
  else{const cx=n===1?.3:0;k.box(cw,.05,.2,'wood',cx,.26,rz);k.box(cw,.22,.04,'wood',cx,.31,rz+.1);for(const s of[-1,1])k.box(.06,.26,.16,'darkwood',cx+s*(cw/2-.06),0,rz);}}
 if(n>=3){lampPost(k,-W/2+.15,zb+.25);lampPost(k,W/2-.3,zb+.25);}if(n>=2)k.defer('books');dress(k,bw,.4,0,zb+.2,n,W,D);}
/* academy.observatory */
function observatory(k,n,W,D){const R=k.race,tl=[0,.45,.55,.7,.8,.9][n];let x=0,z=n===1?0:-.25,y=0,L=null;if(n>=3){L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);z=L.zc;x=L.cx;}
 const tx=x-.25,my=y+.42;if(R==='aliens')k.slab('stadium',.14,.16,.42,'darkwood',tx,y,z,{bevel:.04});else if(R==='kaijin'){k.slab('pent',.3,.3,.06,'darkwood',tx,y,z);k.box(.06,.36,.06,'wood',tx,y+.06,z);}else for(const [a,b] of [[-.15,.12],[.15,.12],[0,-.18]])k.beam([tx+a,y,z+b],[tx,my,z],.022,'darkwood');
 const tg=k.grp(tx,my,z);tg.rotation.z=.75;k.into(tg,()=>{k.cyl(.04+n*.006,.05+n*.008,tl,RW(k,'brass','wood','metal'),0,-tl*.75,0,12);k.cyl(.03,.03,.05,'darkmetal',0,-tl*.75-.05,0,10);if(R==='aliens'){const q=k.tor(.05+n*.008,.008,'rune',0,tl*.22,0);q.rotation.x=PI/2;k.act(q);}});
 const ag=k.grp(x+.3,y+.42,z+.05);k.into(ag,()=>{const r=.12+n*.02;for(const [rx,rz2] of [[PI/2,0],[0,0],[PI/2,.5]]){const t=k.tor(r,.008,RW(k,'brass','copper','brass'),0,0,0,TAU,24);t.rotation.set(rx,0,rz2);}k.sph(.04,'gold',0,0,0,{ws:10,hs:7});});k.spin(ag,'y',.8);k.cyl(.03,.05,.42-.12-n*.02,'brass',x+.3,y,z+.05,8);
 if(n>=3){if(R==='dwarves'){const rd=Math.min(.92-y,L.Dd/2+.02);for(const ry of[0,PI/3,-PI/3])k.tor(rd,.018,'darkmetal',x,y,z,PI,20).rotation.y=ry+PI/2;}else if(R==='aliens'){const g=k.grp(x+L.Lb*.3,y,z);k.into(g,()=>{k.slab('circle',.2,.2,.3,'darkwood',0,0,0,{bevel:.04});k.dbl(sphGeo(.32,16,6,0,.75,1),'wood',0,.3+.32,0).rotation.x=PI;k.rod(.01,.22,'brass',0,.42,0,'y');});k.spin(g,'y',.4);}else{const gz=z-L.Dd/2+.18;frame(k,x-.15,gz,1.0,.9,y,'x');for(const q of[-1,1])k.prop('lampK',x-.15+q*.25,.73,gz+.03,.15,{hang:1,glow:'#ffb070'});const mx=x+L.Lb*.3,mz=z-L.Dd/2+.25,mr=.2,my=.67;for(const q of[-1,1])k.box(.045,my-mr-y+.02,.045,'wood',mx+q*.12,y,mz);k.tor(mr,.03,'darkwood',mx,my,mz,TAU,20);k.tor(mr+.035,.008,'brass',mx,my,mz,TAU,20);k.sprite('glow','#f4f0e0',mx,my,mz+.02,.35,.35,{opacity:.55,flicker:.15});k.prop('ofuda',x-.15,y,gz+.05,.12);}}
 if(n===1){k.defer('lenses');return;}if(L)dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L?L.gz:.62,['books','lenses','paper','books','lenses'].slice(0,Math.min(5,n+1)));}
/* library.bookshelf: always one level tall */
function bookshelf(k,n,W,D){const R=k.race,sw=W-.2,rows=D===1?[[0,1]]:D===2?[[-.17,-1],[.17,1]]:[[-.72,-1],[-.38,1],[.38,-1],[.72,1]];const fill=RW(k,'spines','data','scrolls'),sb=RW(k,'wood','wood','darkwood'),nm=Math.max(1,Math.round(sw/1.0));
 const units=D===1?[0]:D===2?[0]:[-.55,.55];units.forEach(uz=>{const dd=D===1?.32:.66;for(let i=0;i<=nm;i++){const px=-sw/2+i*sw/nm;if(R==='aliens'){k.slab('stadium',.06,dd,1,'wood',px,0,uz,{bevel:.02});k.act(k.box(.01,.9,.01,'rune',px,.05,uz+dd/2));}else if(R==='kaijin')k.box(.05,1,dd,'wood',px,0,uz);else k.slab('oct',.1,dd,1,'stone',px,0,uz,{bevel:.01});}
  for(const sy of[.0,.25,.5,.75])k.box(sw,.022,dd,sb,0,sy,uz);k.box(sw+(R==='kaijin'?.16:.04),.03,dd+(R==='kaijin'?.06:0),R==='kaijin'?'darkwood':sb,0,.97,uz);k.box(sw,.96,.015,'darkwood',0,.01,uz);});
 rows.forEach(([rz,f])=>{for(const sy of[.022,.272,.522,.772])k.box(sw-.04,.2,.012,fill,0,sy,rz+f*.13);});if(R==='kaijin')for(let i=0;i<nm;i++)k.prop('ofuda',-sw/2+(i+.5)*sw/nm,.6,rows[rows.length-1][0]+.16,.12);}
/* temple.altar */
function altar(k,n,W,D){const R=k.race,aw=[0,.9,1.1,1.4,1.7,2.0][n],ad=[0,.5,.6,.65,.7,.9][n];let x=0,z=D===1?0:-.25,y=0,L=null;if(n>=3){L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);z=L.zc;x=L.cx;}const sh=shapeT(k);
 k.slab(sh,aw,ad,.07,'stone',x,y,z,{bevel:.01});const by=y+.07;k.slab(sh,aw*.72,ad*.7,.3,RW(k,'stone','wood','stone'),x,by,z,{bevel:.012});const ty=by+.3;
 if(R==='kaijin'){k.slab('pent',aw*.72+.05,ad*.7+.05,.026,'darkwood',x,ty-.018,z);k.mesh(new THREE.LatheGeometry([[0,0],[.12,.01],[.16,.06],[.12,.1]].map(p=>new THREE.Vector2(p[0],p[1])),8),'shell',x,ty+.01,z);}
 else if(R==='aliens'){const g=k.grp(x,ty+.25,z);k.into(g,()=>{k.tor(.14,.015,'copper',0,0,0,TAU,24).rotation.x=PI/2;k.act(k.tor(.1,.008,'rune',0,0,0,TAU,20));});k.spin(g,'y',1);}
 else{k.box(aw*.74,.012,ad*.5,'redcloth',x,ty,z);k.box(aw*.5,.14,.01,'redcloth',x,ty-.13,z+ad*.35+.002);k.box(aw*.5,.02,.012,'goldcloth',x,ty-.14,z+ad*.35+.004);}
 k.act(k.mesh(new THREE.OctahedronGeometry(.06),'rune',x,ty+.12,z));k.sprite('glow',k.col('rune'),x,ty+.12,z,.4,.4,{opacity:.7,flicker:.25});
 for(let i=0;i<Math.min(4,n+1);i++){const px=x+(i-Math.min(4,n+1)/2+.5)*aw*.18;k.prop(i%2?'flowers':'candle',px,ty,z+ad*.22,i%2?.12:.08);if(i%2===0)k.sprite('flame',k.col('fire'),px,ty+.1,z+ad*.22,.03,.06,{flicker:1,active:false});}
 if(n>=3)for(const s of(n===5?[-1,-.4,.4,1]:[-1,1]))brazier(k,x+s*aw*.48,z+ad*.45,y,.42);if(L)dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);if(n>=2)goods(k,W,L?L.gz:.62,['candles','herbs','candles','flowers','herbs'].slice(0,Math.min(5,n+1)));}
/* temple.reliquary */
function reliquary(k,n,W,D){const R=k.race,ps=[0,.4,.5,.6,.7,.8][n];let x=0,z=D===1?0:-.25,y=0,L=null;if(n>=3){L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);z=L.zc;x=L.cx;}const sh=shapeT(k);
 k.slab(sh,ps,ps,.3,RW(k,'stone','wood','brick'),x,y,z,{bevel:.012});k.slab(sh,ps*.8,ps*.8,.05,RW(k,'darkstone','darkwood','darkwood'),x,y+.3,z);const t=y+.35,s=.6+n*.1;
 if(R==='kaijin'){k.dbl(sphGeo(.17*s,14,6,PI/2,PI/2,1),'shell',x,t+.12*s,z).scale.y=.7;k.act(k.sph(.06*s,'pearl',x,t+.12*s,z,{ws:12,hs:8}));k.sprite('glow','#fff4e0',x,t+.14*s,z,.35*s,.35*s,{opacity:.6});}
 else{k.box(.2*s,.1*s,.13*s,'gold',x,t,z);k.box(.22*s,.03*s,.15*s,'gold',x,t+.1*s,z);k.prop('gem',x,t+.13*s,z+.02,.04,{c:'#c03040'});k.sph(.17*s,'glass',x,t,z,{tl:PI/2});
  if(R==='aliens'){const pts=[];for(let j=0;j<=40;j++){const a=j/40*TAU*3;pts.push([Math.cos(a)*.22*s,j/40*.3,Math.sin(a)*.22*s]);}const g=k.grp(x,t,z);k.into(g,()=>k.tube(pts,.008,'copper',80));k.spin(g,'y',.8);{const q=k.tor(.22*s,.008,'rune',x,t+.32,z);q.rotation.x=PI/2;k.act(q);}}}
 if(n>=3)for(let i=0;i<4;i++){const a=i*PI/2+PI/4,cx=x+Math.cos(a)*(ps*.75),cz=z+Math.sin(a)*(ps*.6);if(R==='aliens')k.prop('lampA',cx,y,cz,.24,{glow:'#8ff6ff'});else{k.cyl(.02,.03,.4,R==='kaijin'?'wood':'brass',cx,y,cz,6);k.prop('candle',cx,y+.4,cz,.08);k.sprite('flame',k.col('fire'),cx,y+.5,cz,.03,.06,{flicker:1,active:false});}}
 if(L)dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);if(n>=2)goods(k,W,L?L.gz:.62,['gold','glass','candles','gold','glass'].slice(0,Math.min(5,n+1)));}
/* meadhall.long_table */
function longtable(k,n,W,D){const R=k.race,tl=[0,1.6,1.7,2.6,3.5,3.6][n],td=[0,.42,.55,.6,.65,.95][n],z=D===1?0:-.1;const t=bench(k,tl,td,0,z,.45);
 const ns=Math.max(2,Math.round(tl/.45));for(const s of[-1,1]){const sz=z+s*(td/2+.18);if(R==='aliens')for(let i=0;i<ns;i++)k.slab('circle',.2,.2,.26,'darkwood',-tl/2+.2+i*(tl-.4)/(ns-1),0,sz,{bevel:.04});else if(R==='kaijin')for(let i=0;i<ns;i++)k.box(.22,.04,.22,'redcloth',-tl/2+.2+i*(tl-.4)/(ns-1),0,sz);else{k.slab('oct',tl*.92,.17,.06,'wood',0,.22,sz,{bevel:.01});for(const q of[-1,1])k.slab('oct',.12,.15,.22,'stone',q*tl*.38,0,sz,{bevel:.008});}}
 for(let i=0;i<ns;i++){const px=-tl/2+.2+i*(tl-.4)/(ns-1);for(const s of[-1,1]){k.cyl(.06,.06,.008,'plate',px,t,z+s*td*.28,12);if((i+s)%2)k.prop('mug',px+.08,t,z+s*td*.3,.07);else k.prop('bread',px,t+.008,z+s*td*.28,.05);}}
 k.cyl(.12,.12,.01,'plate',0,t,z,14);k.sph(.09,'roast',0,t+.05,z,{ws:10,hs:7}).scale.set(1.3,.75,1);k.rod(.01,.2,'plate',.12,t+.05,z,'x');if(n>=3)k.prop('flowers',-tl*.25,t,z,.2);if(n===5){k.prop('candle',tl*.25,t,z,.1);k.sprite('flame',k.col('fire'),tl*.25,t+.12,z,.03,.06,{flicker:1,active:false});}
 if(n>=4){lampPost(k,-W/2+.12,-D/2+.15);lampPost(k,W/2-.3,-D/2+.15);}dress(k,tl,td+.6,0,z,n,W,D);}
/* meadhall.hearth */
function hearthSt(k,n,W,D){const R=k.race,hw=[0,.9,1.2,1.6,2.1,2.4][n],z=D===1?-.12:-D/2+.35;
 if(R==='dwarves'){k.slab('oct',hw,.3,.62,'stone',0,0,z-.1,{bevel:.01});k.box(hw*.6,.4,.12,'soot',0,.02,z+.02);for(const s of[-1,1])k.slab('oct',.22,.36,.55,'stone',s*(hw/2-.11),0,z+.08,{bevel:.01});k.box(hw+.06,.06,.4,'stone',0,.55,z+.06);k.cyl(.1+hw*.03,Math.min(.24,hw*.18),.92-.61,'stone',0,.61,z-.05,8);
  for(let i=0;i<3;i++)k.log(.3,.04,-.05+i*.05,.05+i*.03,z+.1).rotation.y=i;k.act(k.lump(.05,'ember',0,.03,z+.1));for(const s of[-1,0,1])k.sprite('flame',k.col('fire'),s*.08,.17,z+.15,.12,.26,{flicker:1});k.sprite('glow',k.col('fire'),0,.18,z+.25,.6,.6,{opacity:.7,flicker:.3});
  const sp=(z2,len)=>{for(const s of[-1,1])k.box(.03,.4,.03,'darkmetal',s*len/2,0,z2);const g=k.grp(0,.38,z2);k.into(g,()=>{k.rod(.01,len+.1,'darkmetal',0,0,0,'x');k.sph(.07,'roast',0,0,0,{ws:10,hs:7}).scale.set(1.4,.8,1);});k.spin(g,'x',1);};sp(z+.3,hw*.55);if(n>=3){k.sph(.13,'darkmetal',hw*.3,.18,z+.32,{ts:PI/2,tl:PI/2});k.act(k.cyl(.11,.11,.006,'wine',hw*.3,.18,z+.32,12));}fume(k,0,.93,z-.05);}
 else if(R==='aliens'){const pw=hw*.8,pd=n>=3?.7:.55,t=pw/pd>1.4?'stadium':'circle';k.slab(t,pw,pd,.12,'wood',0,0,z+.2,{hole:[pw-.16,pd-.16],bevel:.02});k.slab(t,pw-.16,pd-.16,.03,'darkmetal',0,0,z+.2);k.act(k.slab(t,pw-.3,pd-.3,.01,'fire',0,.03,z+.2));k.sprite('glow',k.col('fire'),0,.12,z+.2,pw,pw*.6,{opacity:.6,flicker:.3});
  for(let i=0;i<5;i++)k.box(pw-.2,.01,.012,'darkmetal',0,.1,z+.2-pd*.3+i*pd*.15);const g=k.grp(0,.3,z+.2);k.into(g,()=>{const gr=Math.min(pw*.3,pd*.38);k.tor(gr,.012,'copper',0,0,0,TAU,24).rotation.x=PI/2;for(let i=0;i<4;i++){const a=i*PI/2;k.sph(.05,'roast',Math.cos(a)*gr,-.03,Math.sin(a)*gr,{ws:8,hs:6});}});k.spin(g,'y',.6);k.sprite('holo|318°',k.col('rune'),pw/2+.05,.5,z,.2,.15,{normal:true});fume(k,0,.2,z+.2);}
 else{const pw=hw,pd=n>=3?.85:.62;k.slab('pent',pw,pd,.18,'stone',0,0,z+.25,{hole:[pw-.16,pd-.16],bevel:.01});k.slab('pent',pw-.14,pd-.14,.006,'water',0,.13,z+.25);for(let i=0;i<Math.round(hw*5);i++){const a=i/Math.round(hw*5)*TAU;k.lump(.05+hash(i)*.04,'darkstone',Math.cos(a)*(pw/2-.04),.18,z+.25+Math.sin(a)*(pd/2-.06));}
  for(let i=0;i<Math.min(4,n+1);i++)k.emit({type:'smoke',color:'#f4fbff',normal:true,x:(i-1)*pw*.25,y:.14,z:z+.25,n:6,life:2.4,vel:[0,.18,0],spread:.15,drift:.06,size:[.1,.35],opacity:.4});k.tube([[pw/2,.5,z-.1],[pw/2-.1,.45,z+.05],[pw/2-.2,.3,z+.15]],.018,'bamboo',12);k.box(.05,.5,.05,'wood',pw/2+.02,0,z-.12);brazier(k,Math.max(-W/2+.14,-pw/2-.12),n===1?z+.3:z+.75,0,.35);}
 dress(k,hw,.7,0,z+.2,n,W,D);if(n>=2)goods(k,W,(z+.6+D/2)/2+.12,['berries','coal','mugs','berries','bread'].slice(0,Math.min(5,n+1)));}

/* ======================= remaining stations, part 5 (monuments) ======================= */
Kit.prototype.water=function(w,y0,y1,x,z,ry=0){if(this.ghost)return;const m=new THREE.MeshBasicMaterial({color:'#cfefff',map:waterTex(),transparent:true,opacity:.8,depthWrite:false,side:THREE.DoubleSide});m.name='fx_water';const p=new THREE.Mesh(new THREE.PlaneGeometry(w,y0-y1),m);p.userData.ownMat=true;p.rotation.y=ry;this.put(p,x,(y0+y1)/2,z);this.act(p);return p;};
/* garden.planter */
function planter(k,n,W,D){const R=k.race,pw=[0,1.3,1.5,2.4,3.3,3.5][n],pd=[0,.5,.8,.9,.95,1.5][n],x=n===1?-.2:0,z=D===1?0:-D/2+pd/2+.2;let top;
 if(R==='aliens'){k.slab('stadium',pw,pd,.1,'wood',x,0,z,{bevel:.02});k.slab('stadium',pw-.04,pd-.04,.22,'glass',x,.1,z);k.slab('stadium',pw-.1,pd-.1,.16,'soil',x,.1,z);k.act(k.band('stadium',pw+.01,pd+.01,.012,'rune',x,.08,z,.012));k.sprite('glow',k.col('aether'),x,.3,z,pw*.8,pd*.8,{opacity:.3});top=.26;}
 else if(R==='kaijin'){top=dais(k,pw,pd,x,z,n>=3?2:1);k.slab('pent',pw*.8-.1,pd*.8-.1,.01,'sand',x,top-.002,z);}
 else{k.slab('oct',pw,pd,.3,'stone',x,0,z,{bevel:.012});k.slab('oct',pw-.08,pd-.08,.02,'soil',x,.29,z);top=.31;if(n>=3){k.slab('oct',pw*.5,pd*.55,.2,'stone',x,.31,z,{bevel:.012});k.slab('oct',pw*.5-.08,pd*.55-.08,.02,'soil',x,.5,z);}}
 const nx=Math.max(2,Math.round(pw/.32)),nz=Math.max(1,Math.round(pd/.38));for(let i=0;i<nx;i++)for(let j=0;j<nz;j++){const px=x-pw*.38+i*pw*.76/(nx-1),pz=z+(nz>1?-pd*.28+j*pd*.56/(nz-1):0),inner=R==='dwarves'&&n>=3&&Math.abs(px-x)<pw*.2&&Math.abs(pz-z)<pd*.22,py=inner?.52:top;
  if(R==='kaijin')k.prop((i+j)%3===0?'kelp':(i+j)%3===1?'coral':'flowers',px,py,pz,(i+j)%3===0?.34:.2);else if(R==='dwarves'&&(i+j)%2)k.prop('glowcap',px,py,pz,.14,{glow:'#4fe0d0'});else k.prop('flowers',px,py,pz,.22);}
 dress(k,pw,pd,x,z,n,W,D);if(n>=2)goods(k,W,(z+pd/2+D/2)/2+.05,['herbs','clay','glowcaps','herbs','clay'].slice(0,Math.min(5,n+1)));else{k.defer('clay');}}
/* garden.fountain */
function fountain(k,n,W,D){const R=k.race,sh=shapeT(k),bw=[0,1.2,1.4,2.2,2.8,3.2][n],bd=[0,.78,1.2,1.2,1.25,2.0][n],z=D===1?0:n===5?-.2:-.25;
 k.slab(sh,bw,bd,.25,'stone',0,0,z,{hole:[bw-.16,bd-.16]});k.slab(sh,bw-.12,bd-.12,.05,'stone',0,0,z);k.slab(sh,bw-.16,bd-.16,.01,'water',0,.19,z);if(R==='kaijin')k.band('pent',bw+.05,bd+.05,.026,'darkwood',0,.24,z,.09);
 const cs=segN(k);k.cyl(.08,.1,.45,'stone',0,.2,z,cs);const by=.62;k.mesh(new THREE.LatheGeometry([[0,0],[.08,0],[.22,.06],[.26,.1],[.22,.1],[0,.06]].map(p=>new THREE.Vector2(p[0],p[1])),cs),'stone',0,by,z);k.cyl(.21,.21,.005,'water',0,by+.08,z,cs);
 for(let i=0;i<4;i++){const a=i*PI/2;k.water(.18,by+.06,.22,Math.sin(a)*.25,z+Math.cos(a)*.25,a);}k.cyl(.02,.03,.14,'stone',0,by+.06,z,cs);k.emit({type:'bubble',color:'#d8f4ff',normal:true,x:0,y:by+.2,z,n:8,life:.7,vel:[0,.35,0],spread:.05,drift:.4,g:1.5,size:[.02,.035],opacity:.85});
 k.emit({type:'bubble',color:'#d8f4ff',normal:true,x:0,y:.22,z:z+.25,n:8,life:.6,vel:[0,.2,0],spread:.4,drift:.3,g:1,size:[.02,.03],opacity:.7});
 if(n>=3){k.mesh(new THREE.LatheGeometry([[0,0],[.12,0],[.36,.05],[.4,.09],[.36,.09],[0,.05]].map(p=>new THREE.Vector2(p[0],p[1])),cs),'stone',0,.4,z);k.cyl(.35,.35,.005,'water',0,.47,z,cs);for(let i=0;i<4;i++){const a=i*PI/2+PI/4;k.water(.25,.46,.22,Math.sin(a)*.38,z+Math.cos(a)*.38,a);}}
 if(n>=4)for(const s of[-1,1]){const jx=s*(bw/2-.35);k.cyl(.05,.06,.35,'stone',jx,.2,z,cs);k.emit({type:'bubble',color:'#d8f4ff',normal:true,x:jx,y:.55,z,n:6,life:.8,vel:[-s*.25,.3,0],spread:.03,drift:.1,g:1.2,size:[.02,.03],opacity:.85});}
 if(R==='kaijin'){k.tube([[bw/2-.1,.7,z-bd/2+.1],[bw/2-.25,.65,z-bd/2+.25],[bw/2-.35,.4,z-bd/2+.32]],.02,'bamboo',12);k.box(.05,.72,.05,'wood',bw/2-.08,0,z-bd/2+.08);}
 if(n===5)for(let i=0;i<4;i++){const a=i*PI/2+PI/4;k.prop('flowers',Math.cos(a)*(bw/2+.08),0,z+Math.sin(a)*(bd/2+.08),.26);}
 dress(k,bw,bd,0,z,n,W,D);if(n>=2&&n<5)goods(k,W,(z+bd/2+D/2)/2+.04,['glowcaps','stone','glowcaps'].slice(0,n));}
/* gallery.display_plinth */
function dplinth(k,n,W,D){const R=k.race,ps=[0,.5,.6,.7,.8,.9][n];let x=0,z=D===1?0:-.2,y=0,L=null;if(n>=3){L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);x=L.cx;z=L.zc;}const sh=shapeT(k);
 if(R==='aliens'){k.slab('stadium',ps*.6,ps*.6,.35,'wood',x,y,z,{bevel:.06});k.act(k.band('stadium',ps*.6+.02,ps*.6+.02,.012,'rune',x,y+.3,z,.012));const g=k.grp(x,y+.6,z);k.into(g,()=>{k.tor(.16,.01,'copper',0,0,0,TAU,20).rotation.x=PI/2;k.tor(.12,.01,'rune',0,0,0,TAU,20).rotation.z=.6;});k.spin(g,'y',.7);k.sprite('mol',k.col('rune'),x,y+.6,z,.2,.2,{normal:true});k.sprite('holo|EXHIBIT',k.col('rune'),x+ps*.4,y+.45,z+.1,.2,.15,{normal:true});}
 else{k.slab(sh,ps,ps,.35,'stone',x,y,z,{bevel:.012});k.slab(sh,ps+.06,ps+.06,.04,RW(k,'darkstone','wood','darkwood'),x,y+.35,z);const t=y+.39;
  if(R==='kaijin'){k.dbl(sphGeo(.2,14,6,PI/2,PI/2,1),'shell',x,t+.12,z).scale.y=.6;k.sph(.08,'pearl',x,t+.12,z,{ws:12,hs:8});k.sprite('glow','#fff4e0',x,t+.12,z,.35,.35,{opacity:.5});}
  else if(n%2){statue(k,x,t,z,Math.min(.5,(.92-t)/.78));}else{const g=k.grp(x,t+.25,z);k.into(g,()=>{for(const [a,b] of [[PI/2,0],[0,0],[PI/2,.6]])k.tor(.14,.008,'brass',0,0,0,TAU,24).rotation.set(a,0,b);k.sph(.05,'gold',0,0,0);});k.spin(g,'y',.6);k.cyl(.02,.03,.13,'brass',x,t,z,8);}}
 k.prop(RW(k,'signR','signH','signM'),x+ps*.3,y,z+ps/2+.04,.12);
 if(D>=2){const rz=z+ps/2+.3;for(const s of[-1,1])k.cyl(.02,.03,.35,'brass',x+s*ps*.7,y,rz,8);const pts=[];for(let j=0;j<=10;j++){const f=j/10;pts.push([x-ps*.7+f*ps*1.4,y+.32-Math.sin(f*PI)*.07,rz]);}k.tube(pts,.012,'redcloth',20);}
 if(L)dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);if(n>=3)goods(k,W,L.gz,['stone','pots','stone','pots','stone'].slice(0,n));}
/* guildhall.master_bench */
function masterbench(k,n,W,D){let x,z,bw,t,y=0,L=null;if(n<=2){const h=hand(n);x=h.x;z=h.z;bw=h.w;t=bench(k,h.w,h.d,x,z);}else{L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);bw=L.Lb*.62;x=L.cx-L.Lb*.1;z=L.zc+.08;t=bench(k,bw,.55,x,z,.45,y);}
 k.box(.12,.1,.1,'darkmetal',x-bw/2+.12,t,z+.17);k.prop('books',x+bw*.25,t,z+.08,.09);k.prop('inkpot',x+bw*.36,t,z+.12,.08);k.prop('gear',x,t,z+.1,.06);
 const bh=Math.min(.42,.9-t);if(k.race==='aliens'){k.sprite('holo|ORDERS',k.col('rune'),x,t+.3,z-.2,.26,.19,{normal:true});k.beam([x-bw*.35,t,z-.15],[x-bw*.3,t+.25,z-.05],.02,'wood');k.sph(.025,'brass',x-bw*.3,t+.25,z-.05);}
 else{k.box(bw*.8,bh,.03,RW(k,'darkwood','wood','darkwood'),x,t,z-.27);['saw','hammer','tongs','chisel','axe','saw'].slice(0,n+2).forEach((tl,i,a)=>k.prop(tl,x-bw*.35+i*(bw*.7)/(a.length-1),t+bh-.02,z-.24,Math.min(PH[tl],bh-.08),{hang:1}));}
 if(L){shelf(k,L.cx+L.Lb*.32,y,L.zc-L.Dd/2+.2,L.Lb*.25,'darkwood',[['books',.14],['gear',.1],['scroll',.1]]);lampPost(k,L.cx-L.Lb/2+.15,L.fz-.2,y);dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L.gz,['tools','planks','ingots','crate','tools'].slice(0,n));return;}
 if(n===1){k.defer('tools');return;}goods(k,W,.62,['tools','planks','ingots']);dress(k,bw,.6,x,z,2,W,D);}
/* guildhall.assay_table */
function assay(k,n,W,D){const R=k.race;let x,z,bw,t,y=0,L=null;if(n<=2){const h=hand(n);x=h.x;z=h.z;bw=h.w;t=bench(k,h.w,h.d,x,z);}else{L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);bw=L.Lb*.6;x=L.cx-L.Lb*.12;z=L.zc+.06;t=bench(k,bw,.6,x,z,.45,y);}
 const s=.8+n*.08,sx=x-bw*.2;
 if(R==='aliens'){k.slab('circle',.3*s,.3*s,.03,'darkmetal',sx,t,z);const g=k.grp(sx,t+.15*s,z);k.into(g,()=>{const q=k.tor(.16*s,.012,'wood',0,0,0,TAU,24);q.rotation.x=PI/2;k.act(k.tor(.13*s,.008,'rune',0,0,0,TAU,20));});k.spin(g,'y',1.4);k.box(.12,.04,.05,'gold',sx,t+.03,z);k.sprite('holo|Au 98.4%',k.col('rune'),sx+.25,t+.3,z-.1,.24,.17,{normal:true});}
 else{const ph=Math.min(.32*s,.88-t);k.cyl(.012,.015,ph,R==='kaijin'?'metal':'brass',sx,t,z,8);k.cyl(.06,.07,.02,R==='kaijin'?'metal':'brass',sx,t,z,10);k.box(.4*s,.012,.012,R==='kaijin'?'metal':'brass',sx,t+ph,z);
  for(const q of[-1,1]){const px=sx+q*.19*s;k.box(.004,.14*s,.004,'darkmetal',px,t+ph-.14*s,z);if(R==='kaijin'){k.dbl(sphGeo(.06*s,12,5,PI/2,PI/2,1),'shell',px,t+ph-.12*s,z).scale.y=.4;if(q>0)k.sph(.02,'pearl',px,t+ph-.12*s,z,{ws:6,hs:5});}else{k.cyl(.06*s,.05*s,.012,'brass',px,t+ph-.15*s,z,12);if(q<0)k.box(.05,.02,.03,'gold',px,t+ph-.138*s,z);}}}
 const ni=[0,2,3,4,5,6][n];for(let i=0;i<ni;i++)for(let l=0;l<2;l++)k.box(.1,.035,.045,['iron','silver','gold'][(i+l)%3],x+bw*.1+i*.11,t+l*.035,z+.08);k.prop('books',x+bw*.38,t,z-.12,.08);
 if(L){lampPost(k,L.cx-L.Lb/2+.15,L.fz-.2,y);dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);goods(k,W,L.gz,['ingots','ore','ingots','crate','ingots'].slice(0,n));return;}
 if(n===1){k.defer('ingots');return;}goods(k,W,.62,['ingots','ore','crate']);dress(k,bw,.6,x,z,2,W,D);}
/* warhall.weapon_rack */
function weaponrack(k,n,W,D){const rw=[0,1.5,1.6,2.5,3.4,3.5][n];let y=0,x=0,z=D===1?0:-.35,L=null,deep=n>=3;if(n>=3){L=lay(n,W,D);y=base(k,L.Lb,L.Dd,L.cx,L.zc,n);x=L.cx;z=L.zc;}
 for(const s of[-1,1])frame(k,x+s*rw/2,z,.3,.88,y,'z');for(const hy of[.3,.72])k.box(rw,.04,.05,RW(k,'darkwood','darkwood','darkwood'),x,y+hy,z);if(k.race==='aliens')k.act(k.box(rw,.01,.01,'rune',x,y+.75,z+.03));
 const nw=Math.round(rw/.17);for(const f of deep?[1,-1]:[1])for(let i=0;i<nw;i++){const px=x-rw/2+.12+i*(rw-.24)/(nw-1),pz=z+f*.07,c=i%4;if(c===0)k.prop('spear',px,y+.02,pz,.82);else if(c===1)k.prop('shield',px,y+.7,pz+f*.02,.2,{hang:1});else if(c===2)k.prop('sword',px,y+.29,pz,.36,{hang:1});else k.prop('bow',px,y+.7,pz,.36,{hang:1});}
 if(L)dress(k,L.Lb,L.Dd,L.cx,L.zc,n,W,D);if(n>=2)goods(k,W,L?L.gz:.55,['weapons','planks','weapons','crate','weapons'].slice(0,Math.min(5,n+1)));}
/* warhall.sparring_ring */
function sparring(k,n,W,D){const R=k.race,rw=[0,1.75,1.75,2.7,3.6,3.7][n],rd=[0,.85,1.6,1.6,1.65,2.6][n];
 if(R==='aliens'){hover(k,'circle',rw,rd,0,0);for(const hy of[.22,.4])k.act(k.band('circle',rw-.1,rd-.1,.02,'rune',0,hy,0,.01));for(let i=0;i<6;i++){const a=i*TAU/6;k.slab('stadium',.07,.09,.35,'wood',Math.cos(a)*(rw/2-.05),.1,Math.sin(a)*(rd/2-.05),{bevel:.025});}
  k.slab('stadium',.12,.14,.5,'darkwood',rw*.18,.1,0,{bevel:.04});k.sph(.07,'wood',rw*.18,.66,0);k.sprite('holo|HIT',k.col('rune'),rw*.18,.78,.1,.16,.12,{normal:true});}
 else if(R==='kaijin'){k.slab('rect',rw,rd,.12,'clay',0,0,0,{bevel:.03});k.slab('rect',rw-.06,rd-.06,.006,'sand',0,.12,0);const rr=Math.min(rw,rd)*.42;k.tor(rr,.025,'rope',0,.135,0,TAU,32).rotation.x=PI/2;k.prop('shell',-rw/2+.15,.12,rd/2-.12,.06);basket(k,rw/2-.18,rd/2-.18,'flour');
  if(n>=4){for(const a of[-1,1])for(const b of[-1,1])k.box(.06,.8,.06,'wood',a*(rw/2-.08),.12,b*(rd/2-.08));roof(k,rw*.8,rd*.85,0,.8,0);}}
 else{k.slab('rect',rw,rd,.03,'sand',0,0,0);for(const a of[-1,1])for(const b of[-1,1]){k.slab('oct',.1,.1,.58,'darkwood',a*(rw/2-.06),0,b*(rd/2-.06),{bevel:.01});k.box(.12,.03,.12,'brass',a*(rw/2-.06),.58,b*(rd/2-.06));}
  for(const h of[.2,.34,.48]){for(const b of[-1,1])k.box(rw-.12,.015,.015,'rope',0,h,b*(rd/2-.06));for(const a of[-1,1])k.box(.015,.015,rd-.12,'rope',a*(rw/2-.06),h,0);}}
 dummy(k,-rw*.2,R==='kaijin'?.126:R==='aliens'?.1:.03,0);if(n>=3&&R!=='aliens')dummy(k,rw*.15,R==='kaijin'?.126:.03,-rd*.15);
 if(n>=2&&R!=='kaijin')k.defer('weapons');dress(k,rw,rd,0,0,n,W,D);}

/* ======================= registry + notes for every station ======================= */
const RB=(f)=>(k,n)=>f(k,n,SZ[n].w,SZ[n].d);
Object.assign(BUILD,{joinery:RB(joinery),clamp:RB(clamp),stonecut:RB(stonecut),carving:RB(carving),glassf:RB(glassf),grinder:RB(grinder),spinning:RB(spinning),loom:RB(loom),sewing:RB(sewing),millstone:RB(millstone),oven:RB(oven),vats:RB(vats),
 bloomery:RB(bloomery),crucible:RB(crucible),aetherf:RB(aetherf),anvil:RB(anvilSt),rolling:RB(rolling),tinker:RB(tinker),assembly:RB(assembly),mortar:RB(mortarSt),attune:RB(attune),athanor:RB(athanor),papervat:RB(papervat),colourmill:RB(colourmill),desk:RB(desk),easel:RB(easelSt),
 lectern:RB(lecternSt),observatory:RB(observatory),attune2:RB(attune),copydesk:RB(desk),bookshelf:RB(bookshelf),altar:RB(altar),reliquary:RB(reliquary),longtable:RB(longtable),hearth:RB(hearthSt),planter:RB(planter),fountain:RB(fountain),easel2:RB(easelSt),dplinth:RB(dplinth),masterbench:RB(masterbench),assay:RB(assay),weaponrack:RB(weaponrack),sparring:RB(sparring)});
const WS=[['carpentry','Carpentry',['saw','joinery']],['kiln','Kilnworks',['clamp','kiln']],['masonry','Masonry',['stonecut','carving']],['glassworks','Glassworks',['glassf','grinder']],['textiles','Textile Hall',['spinning','loom','sewing']],['kitchen','Kitchen & Brewhouse',['millstone','oven','vats']],
 ['smelter','Smelter',['bloomery','crucible','aetherf']],['forge','Forge',['anvil','rolling']],['artificer',"Artificer's Workshop",['tinker','assembly']],['alchemy',"Alchemist's Laboratory",['alembic','mortar','attune','athanor']],['scriptorium','Scriptorium',['papervat','colourmill','desk','easel']],['academy','Academy',['lectern','observatory','attune2']],
 ['library','Library · monument',['copydesk','bookshelf']],['temple','Temple · monument',['altar','reliquary']],['meadhall','Mead Hall · monument',['longtable','hearth']],['garden','Garden · monument',['planter','fountain']],['monument','Gallery · monument',['easel2','dplinth']],['guildhall','Guildhall · monument',['masterbench','assay']],['warhall','War Hall · monument',['weaponrack','sparring']]];
const GEN5=t=>['Small '+t.toLowerCase(),t,'Large '+t.toLowerCase(),'Great '+t.toLowerCase(),'Grand '+t.toLowerCase()];
function S(key,id,tab,recipe,neutral,grow,spin,active,looks,names={},sizes={}){const races={};for(const r of['dwarves','aliens','kaijin']){const nm=names[r]||tab;races[r]={name:nm,look:looks[r],sizes:sizes[r]||GEN5(nm),sug:sizes[r]?2:0};}DESIGN[key]={id,tab,recipe,neutral,grow,spin,active,races};}
S('joinery','carpentry.joinery_bench','Joinery bench','3 Planks + Cloth → Furniture · Literate: Furniture + Gold Leaf + Pigments → Fine Furniture · 2 Logs → Rough Furniture · beds, spears, bows, shields, gears, scaffold, tableware','The all-purpose woodworking bench: vice, boards and a chair in progress. From size 3 it stands on a raised base with a turning lathe behind it.','Bench → bench and tool rail → raised bench with lathe → lathe gets a flywheel → full shop with overhead rail and a bed frame in progress.','Lathe spindle (3+), lathe flywheel (4+).','Lantern glow; rune band, glow strips or nothing per race.',{dwarves:'Chamfered oak bench on stone blocks, octagonal plinth, iron lathe.',aliens:'Stadium bench on one pedestal, white lathe with a cyan guide line.',kaijin:'Low trapezoid lacquer bench on splayed red legs, lathe under a black cap.'},{},{dwarves:['Joiner\'s horse','Joinery bench','Turning bench','Joinery shop','Master joinery']});
S('clamp','kiln.charcoal_clamp','Charcoal clamp','Logs → 2 Charcoal · Unskilled','One smouldering mound of logs under earth, with vents along the top and glowing ports at the base. It grows longer and gets more vents with size.','A small heap → bigger mound → long clamp with 2 vents → 3 vents → the widest clamp with 4 vents.','None.','Port glow, smoke, steam or bubbles from the vents.',{dwarves:'Turfed earth mound inside an octagonal stone curb with a rune band; iron vent pipes with brass caps.',aliens:'A pyrolysis pod: a soft, rounded ceramic dome on a hover pad, venting steam.',kaijin:'Mound on a pentagonal dais, ringed by straw rope and paper streamers; bamboo vents bubble.'},{aliens:'Pyrolysis pod'});
S('stonecut','masonry.stonecutter',"Stonecutter's block",'Stone → 2 Stone Blocks · 2 Stone → Sand · Unskilled','Squares raw stone into blocks. Hand-sawn on a low table at sizes 1–2; from size 3 one powered cutter on a carriage, cooled with dripping water.','Hand frame saw → bigger table → powered cutter → longer bed and bigger blade → largest cutter and stockyard.','Cutter blade, drive wheel, line shaft (3+).','Dust, water drip or plasma sparks.',{dwarves:'Stone block on an octagonal plinth, circular blade under an octagonal iron hood, rune flywheel.',aliens:'A plasma wire under an arched gantry slices the block; turbine drive.',kaijin:'Blade beneath a torii frame, water wheel drive, pentagonal dais.'},{aliens:'Wire cutter'});
S('carving','masonry.carving_block','Carving plinth','3 Stone Blocks + Tools → Sculptures · Literate · Stone Blocks + Glimmer Dust → Runestones · Scholar','One statue in progress on a plinth, its lower half still rough block. The statue grows with size, a runestone glows beside it, and scaffolding goes up from size 4.','Small figure → bigger figure and runestone → raised base → scaffolding → the largest figure.','Aliens: scanning ring (4+).','Stone dust; runestone glow.',{dwarves:'Octagonal plinth, timber scaffold, glowing runestone pillar.',aliens:'Round plinth; a hovering ring of emitter arms sculpts by beam.',kaijin:'Pentagonal plinth with a lacquer lip, bamboo scaffold lashed with rope.'});
S('glassf','glassworks.glass_furnace','Glass furnace','2 Sand + Charcoal → 2 Glass · Unskilled · Stained Glass, Bronze Lantern · Literate','One domed furnace whose glory holes multiply with size, a marver table with blowpipes, and from size 3 an attached annealing oven with finished glass on top.','1 glory hole → 2 → + annealing oven → 3 holes, twin chimneys → 4 holes.','None.','Glory-hole fire, molten gather on the blowpipe, smoke or steam.',{dwarves:'Stepped octagonal brick furnace with brass doors and rune band.',aliens:'Ceramic capsule with plasma portholes and a stadium-shaped annealer.',kaijin:'Pentagonal tiered furnace with round stoke ports and black lacquer lips.'});
S('grinder','glassworks.grinding_wheel','Grinding wheel','Glass → 2 Lenses · Rough gems → Cut gems · Literate/Scholar · Glimmer Lamp','Treadle wheel at size 1; a lap table joins at 2; from size 3 one big wheel standing in a water trough drives a lapidary bench whose laps multiply.','Treadle wheel → + lap table → big wheel and 1 lap → 2 laps → 3 laps.','Wheel, laps.','Sparks off the wheel; aliens: plasma rim.',{dwarves:'Stone wheel on dark timber, octagonal trough.',aliens:'Teal composite disc with a plasma rim, stadium trough.',kaijin:'Stone wheel cooled by a bamboo pipe, trapezoid lacquer trough.'});
S('spinning','textiles.spinning_wheel','Spinning wheel','2 Fiber → 2 Thread · 2 Fiber → Rope · 2 Fiber → 3 Rushlights · Unskilled','A spinning wheel and distaff; from size 3 a spinning frame with a row of spindles, run by a big wheel.','Wheel → great wheel → 6 spindles → 8 → 10.','Wheel, drum (3+).','None.',{dwarves:'Oak wheel with brass hub; octagonal plinth.',aliens:'White ring wheel with a glowing inner ring and teal drum.',kaijin:'Red lacquer wheel; torii-framed spinning frame.'},{aliens:'Spin frame'});
S('loom','textiles.loom','Loom','2 Thread → Cloth · 3 Thread → Woven Rug · 2 Cloth + 2 Pigments → Tapestry · Unskilled','One loom that gets wider at every size: warp threads, heddles, beater and a growing roll of cloth. Overhead harness from 4; flying-shuttle drive at 5.','Narrow loom → wider with heddles → on a base → twin heddles and harness → widest, with drive wheel.','Drive wheel (5).','Aliens: weave hologram.',{dwarves:'Oak side frames with brass caps.',aliens:'Stadium pylons and a glowing top rail.',kaijin:'Each side frame is a small torii.'});
S('sewing','textiles.sewing_table','Sewing table','2 Cloth + Thread → Clothing · Pearl Strand · Fine Clothing · Padded Jerkin · Straw Pallet','A cutting table with cloth and spools, dress forms beside it, a hanging fabric rail from size 3 and a treadle machine from 4.','Table + 1 form → 2 forms → raised table and fabric rail → treadle machine → 3 forms.','Treadle wheel (4+).','None.',{dwarves:'Chamfered oak table on stone blocks.',aliens:'Stadium table on a pedestal with a glow band.',kaijin:'Low trapezoid table, torii-framed fabric rail.'});
S('millstone','kitchen.millstone','Millstone','2 Grain → Flour · Unskilled','One pair of millstones in a tun, with a hopper above and a flour spout. Hand-turned quern at size 1; from size 3 driven by the race\'s wheel through a gear.','Quern → bigger stones → driven stones → bigger → largest stones.','Runner stone; drive wheel and gear (3+).','Flour dust.',{dwarves:'Octagonal oak tun, rune flywheel.',aliens:'Round white housing, turbine drive.',kaijin:'Pentagonal lacquer tun, water wheel.'});
S('oven','kitchen.oven','Oven','2 Flour + Charcoal → 2 Bread · Unskilled','One bread oven with a domed top, a hanging peel and a dough table. More mouths and chimneys as it grows.','1 mouth → bigger → 2 mouths → twin chimneys → 3 mouths.','None.','Fire at every mouth; smoke, steam or bubbles.',{dwarves:'Stepped octagonal brick oven with brass doors.',aliens:'Rounded capsule oven with plasma portholes.',kaijin:'Pentagonal tiered oven with lacquer lips.'});
S('vats','kitchen.vats','Fermenting vats','3 Berries + Glass → Berry Wine · Unskilled','One fermenting vat that gets bigger, with a ladder, a stirring paddle from size 4 and a wine press from size 3.','Small vat → bigger with ladder → + press → + paddle → biggest vat.','Paddle (4+).','None.',{dwarves:'Oak vat with iron hoops.',aliens:'Glass tank of red wine between white caps.',kaijin:'Five-sided red lacquer tub with a gold band.'});
S('bloomery','smelter.bloomery','Bloomery','2 Ore + Charcoal → Ingot (copper, tin, iron, silver, gold) · Unskilled','A tall narrow shaft furnace with bellows; slag and a glowing bloom at the mouth. Grows wider and taller.','Small shaft → taller → wider → wider → tallest.','Bellows crank or blower fan.','Fire, molten bloom, smoke.',{dwarves:'Octagonal brick shaft, hand bellows.',aliens:'Rounded capsule shaft, fan blower.',kaijin:'Pentagonal shaft, lacquer fan box.'});
S('crucible','smelter.crucible','Crucible furnace','2 Copper + Tin → 2 Bronze · Iron + 2 Charcoal → Steel · Literate','A low furnace with a crucible on top pouring into a channel and a row of ingot moulds that lengthens with size; a tilting frame from 3.','2 moulds → 3 → + tilting frame → 5 → 6.','None.','Molten crucible, channel and moulds.',{dwarves:'Octagonal brick furnace, oak frame.',aliens:'Capsule furnace, stadium gantry.',kaijin:'Pentagonal furnace under a torii frame.'});
S('aetherf','smelter.aether_furnace','Aether furnace','2 Aetherite + Quicksilver + Ceramics → Aether Ingot · Scholar','A furnace with a glass window onto its glowing core, feeding conduits to crystal pylons; one more conduit per size.','1 conduit → 2 → 3 on a base → 4 → 5.','Aliens: containment rings.','Core glow, conduits.',{dwarves:'Octagonal tower ringed with runes; crystals on stone pillars.',aliens:'Plasma furnace: capsule with spinning containment rings and stadium pylons.',kaijin:'Vent forge: pentagonal furnace venting bubbles, coral and pearl-topped pillars.'},{aliens:'Plasma furnace',kaijin:'Vent forge'});
S('anvil','forge.anvil','Anvil','Tools, Sword, War Axe, Plate Armour, Shield, Gold Leaf, Jewellery, Regalia, Silverware, Excavator Bucket','Anvil on a stump beside a small hearth; a quench trough from size 2 and a trip hammer from 4. Sparks fly while it works.','Anvil + hearth → + quench → raised base → + trip hammer → biggest anvil.','Trip-hammer cam (4+).','Sparks, hearth fire.',{dwarves:'Octagonal brick hearth, stone quench tub.',aliens:'Capsule hearth, glass quench tank.',kaijin:'Pentagonal hearth, lacquer quench tub.'});
S('rolling','forge.rolling_mill','Rolling & drawing mill','Steel + Charcoal → Steel Plate · Copper Ingot → 4 Copper Wire · Literate','One roll stand with paired rollers and screw-downs that grow with size; driven from 3; a wire-drawing drum from 4.','Small rolls → bigger → driven → + wire drum → largest rolls.','Rollers, drive wheel, wire drum.','None.',{dwarves:'Octagonal iron housings.',aliens:'Stadium housings in white.',kaijin:'Pentagonal lacquer housings with black lips.'});
S('tinker','artificer.tinker_bench',"Tinker's bench",'Cogs, Springs, Scholar\'s Instruments, Clockwork Mechanism','A fine bench with gears and a magnifier arm; a board of turning gears from size 3 and a small orrery at 5.','Bench → bigger → + gear board → bigger → + orrery.','Display gears (3+), orrery (5).','Aliens: assembly hologram.',{dwarves:'Oak bench, candle, brass magnifier.',aliens:'Micro-assembly bench with a hologram.',kaijin:'Bronzesmith\'s low bench.'},{aliens:'Micro-assembly bench',kaijin:"Bronzesmith's bench"});
S('assembly','artificer.assembly_frame','Assembly frame','Grand Orrery, Aether Cell, Steam Engine, Excavator, Power Wagon, Ironclad Power Armour','A gantry with a crane hoisting an engine with a glowing core. The gantry widens and the engine grows; an aether conduit at 4; a power-wagon chassis at 5.','Small hoist → gantry → raised → + conduit → + wagon chassis.','Engine flywheel.','Engine core glow, conduit.',{dwarves:'Oak gantry with a brass crane beam.',aliens:'Assembly gantry of stadium pylons.',kaijin:'Orichalcum frame of torii gates.'},{aliens:'Assembly gantry',kaijin:'Orichalcum frame'});
S('mortar','alchemy.mortar','Arcane mortar','Quartz + 2 Glowcaps → 2 Glimmer Dust · Scholar','One great mortar of glowing glimmer with a turning pestle, a jar shelf from size 2, a mechanical arm from 3.','Small mortar → + shelf → arm-driven → bigger → largest.','Pestle.','Glimmer glow and motes.',{dwarves:'Eight-sided stone mortar.',aliens:'Nanite mill: smooth round white bowl.',kaijin:'Pearl mill: five-sided shell bowl.'},{aliens:'Nanite mill',kaijin:'Pearl mill'});
S('attune','alchemy.attunement_circle','Attunement circle','Quartz + Copper Wire + Glimmer Dust → Resonant Crystal · Scholar · Farseer Orb · Magister','A floor circle of standing stones around a floating crystal; the circle widens and gains a stone per size.','4 stones → 5 → 6 → 7 → 8.','Crystal.','Rune rings, crystal glow, motes.',{dwarves:'Rune circle: eight-sided rune pillars on an octagonal floor.',aliens:'Quantum resonator: pylons on a hover disc.',kaijin:'Tide circle: coral pillars capped with pearls on a pentagonal dais.'},{dwarves:'Rune circle',aliens:'Quantum resonator',kaijin:'Tide circle'});
S('athanor','alchemy.athanor','Athanor','2 Aether Ingot + 2 Gold + 2 Quicksilver + 2 Elixirs → Philosopher\'s Stone · Magister','A tower furnace crowned by a glass philosophic egg of glowing gold, with a fuel bin and a sigil ring; side sand baths from 4.','Small tower → bigger → raised → + sand baths → largest.','None.','Fire, egg glow, sigil ring.',{dwarves:'Stepped octagonal brick tower.',aliens:'Particle crucible: rounded capsule.',kaijin:'Vent crucible: pentagonal tiers.'},{aliens:'Particle crucible',kaijin:'Vent crucible'});
S('papervat','scriptorium.paper_vat','Paper vat','Logs + 2 Fiber → 3 Paper · Unskilled','A vat of pulp with a mould on the rim and a drying line of sheets that lengthens with size; a stamping mill from 3.','Vat + short line → longer → + stamper → longer → longest.','Stamper camshaft (3+).','None.',{dwarves:'Eight-sided stone vat.',aliens:'Glass pulp tank.',kaijin:'Five-sided lacquer tub.'});
S('colourmill','scriptorium.colour_mill','Colour mill','2 Berries + Herbs → 2 Pigments · Charcoal + Herbs → 2 Ink · Unskilled','A grinding slab and muller with pigment pots; from size 3 an edge-runner mill rolling a stone wheel round a ring trough.','Slab → bigger → edge runner → + gear → biggest ring.','Muller, runner wheel, gear.','None.',{dwarves:'Octagonal stone trough.',aliens:'Round white trough.',kaijin:'Pentagonal trough.'});
S('desk','scriptorium.writing_desk','Writing desk','3 Paper + Ink + Cloth → Books · Treatises · Grimoires','A writing desk with candle, ink and stool; from size 3 on a base with shelves and a lamp.','Desk → bigger → raised with shelves → wider → widest.','None.','Aliens: screens.',{dwarves:'Slanted oak desk on stone blocks, candle and stool.',aliens:'Terminal: angled console with holo screens and a seat pod.',kaijin:'Low writing desk, cushion, inkstone and scrolls.'},{aliens:'Terminal',kaijin:'Low writing desk'});
S('easel','scriptorium.easel','Easel','Cloth + Planks + 2 Pigments → Paintings · Literate','One easel whose canvas grows, with a paint table from size 2 and a shelf of finished paintings from 3.','Small canvas → + paint table → larger → larger → largest.','None.','Aliens: hologram.',{dwarves:'Three-legged oak easel.',aliens:'Holo-easel with a glowing frame.',kaijin:'Painted folding screen: more panels at each size.'},{aliens:'Holo-easel',kaijin:'Painted screen'});
S('lectern','academy.lectern','Lectern','Books + 2 Paper → Literate · Literate','A classroom: slate board, lectern and rows of seats. Rows and width grow with size.','1 row → wider → 2 rows → wider → 3 rows.','None.','Aliens: holo board and link halos.',{dwarves:'Slate board, stone lectern, oak benches.',aliens:'Mind-link chairs facing a holo board.',kaijin:'Reading mats and low desks.'},{aliens:'Mind-link chair',kaijin:'Reading mat'});
S('observatory','academy.observatory','Observatory dome','Treatises + Scholar\'s Instruments → Scholar · Scholar','A telescope and a spinning armillary sphere; from size 3 an open dome skeleton, a sensor dish or a moon-viewing deck. Nothing solid ever sits over the telescope.','Telescope → longer → + dome ribs, sensor dish or moon deck → bigger → biggest.','Armillary; aliens dish.','None.',{dwarves:'Brass telescope on a tripod, iron dome ribs.',aliens:'Sensor dome: white telescope and a turning dish.',kaijin:'Moon tower: bronze telescope on an open pentagonal deck, a torii gate with paper lanterns behind it and a round moon gate. Nothing overhead, so the sky stays clear.'},{aliens:'Sensor dome',kaijin:'Moon tower'});
S('attune2','academy.attunement_circle','Attunement circle','Grimoires + Resonant Crystal → Magister · Magister','Same model as the alchemist\'s circle.','4 stones → 5 → 6 → 7 → 8.','Crystal.','Rune rings, crystal glow, motes.',{dwarves:'Rune circle.',aliens:'Neural resonator.',kaijin:'Tide circle.'},{dwarves:'Rune circle',aliens:'Neural resonator',kaijin:'Tide circle'});
S('copydesk','library.copying_desk','Copying desk','2 Paper + Ink → 2 Tomes · Literate (to the Library store)','Same model as the scriptorium writing desk.','Desk → bigger → raised with shelves → wider → widest.','None.','Aliens: screens.',{dwarves:'Slanted oak desk.',aliens:'Data terminal.',kaijin:'Scroll desk.'},{aliens:'Data terminal',kaijin:'Scroll desk'});
S('bookshelf','library.bookshelf','Bookshelf','Books → 3 Tomes · Unskilled','Exactly one level tall. Shelves of book spines run the full width; back-to-back when deep, two pairs at size 5.','Single shelf → back-to-back pair → longer → longer → two pairs.','None.','Aliens: glow strips.',{dwarves:'Lore shelf: oak shelves between octagonal stone pillars.',aliens:'Data stack: white shelves of glowing data blocks.',kaijin:'Scroll racks: red posts, black lacquer shelves full of scroll ends.'},{dwarves:'Lore shelf',aliens:'Data stack',kaijin:'Scroll racks'});
S('altar','temple.altar','Altar','2 Rushlights + Herbs → 2 Offerings · Unskilled','A stepped altar with a glowing relic, candles and flowers; braziers from size 3.','Small → bigger → + 2 braziers → bigger → 4 braziers.','Aliens: resonator ring.','Relic glow, brazier fire.',{dwarves:'Rune altar: red cloth edged in gold.',aliens:'Resonator: turning ring above the relic.',kaijin:'Shell altar on a pentagonal step.'},{dwarves:'Rune altar',aliens:'Resonator',kaijin:'Shell altar'});
S('reliquary','temple.reliquary','Reliquary','Gold Leaf + Glass → 4 Offerings · Literate','A pedestal holding a gold casket under a glass dome; candle stands round it from size 3.','Small → bigger → + candle stands → bigger → biggest.','Aliens: harmonic coil.','Aliens: coil ring.',{dwarves:'Octagonal pedestal, gold casket.',aliens:'Harmonic coil spiralling round the casket.',kaijin:'Pearl reliquary: a great open shell holding a pearl.'},{aliens:'Harmonic coil',kaijin:'Pearl reliquary'});
S('longtable','meadhall.long_table','Long table','2 Bread + Berry Wine → 3 Feasts · Unskilled','A long table set with plates, bread, mugs and a roast; it lengthens with size.','Short → longer → longer → longest → banquet width.','None.','None.',{dwarves:'Oak top on stone trestles, benches both sides.',aliens:'Commons table: stadium top with round stools.',kaijin:'Low table with floor cushions.'},{aliens:'Commons table',kaijin:'Low table'});
S('hearth','meadhall.hearth','Hearth','3 Berries + Charcoal → 2 Feasts · Unskilled','The hall\'s fire, growing wider with size.','Small → wider → + cauldron → wider → widest.','Dwarves: spit. Aliens: rotating grill.','Fire, smoke, steam.',{dwarves:'Stone hearth with cheeks, mantel, chimney and a turning spit.',aliens:'Heat pit: glowing sunken ring under a rotating grill.',kaijin:'Hot spring: pentagonal stone basin, steam, bamboo spout and a brazier.'},{aliens:'Heat pit',kaijin:'Hot spring'});
S('planter','garden.planter','Planter','2 Herbs + Clay → 2 Blooms · Unskilled','One raised bed of plants that grows, tiered from size 3.','Small bed → bigger → tiered → longer → widest.','None.','Aliens: grow glow.',{dwarves:'Octagonal stone bed of flowers and glowcaps.',aliens:'Grow tank: glass trough on a white base.',kaijin:'Coral bed: pentagonal dais of sand, coral and kelp.'},{aliens:'Grow tank',kaijin:'Coral bed'});
S('fountain','garden.fountain','Fountain','2 Glowcaps + Stone Blocks → 3 Blooms · Unskilled','A basin, column and upper bowl with falling water; a second tier from 3 and side jets from 4.','1 bowl → bigger → 2 tiers → + jets → widest, ringed with flowers.','None.','Falling water, splashes.',{dwarves:'Octagonal basin.',aliens:'Mist fountain: round basin.',kaijin:'Tide basin: pentagonal, with a bamboo spout.'},{aliens:'Mist fountain',kaijin:'Tide basin'});
S('easel2','monument.easel','Easel','2 Pigments + Cloth → 2 Masterworks · Literate','Same model as the scriptorium easel.','Small canvas → + paint table → larger → larger → largest.','None.','Aliens: hologram.',{dwarves:'Three-legged oak easel.',aliens:'Holo-easel.',kaijin:'Painted screen.'},{aliens:'Holo-easel',kaijin:'Painted screen'});
S('dplinth','monument.plinth','Display plinth','3 Stone Blocks + Pigments → 3 Masterworks · Literate','A plinth showing a statue or an armillary sphere, with a placard and a rope barrier when deep.','Small → bigger → raised → bigger → biggest.','Armillary; aliens rings.','None.',{dwarves:'Octagonal plinth.',aliens:'Display pylon with a hologram.',kaijin:'Pearl plinth: a pearl in an open shell.'},{aliens:'Display pylon',kaijin:'Pearl plinth'});
S('masterbench','guildhall.master_bench',"Master's bench",'Tools + 2 Planks → 3 Commissions · Unskilled','A bench with a tool board, ledger and vice; shelves and a lamp from size 3.','Bench → bigger → raised → bigger → biggest.','None.','Aliens: hologram.',{dwarves:'Oak bench, tool board of hanging tools.',aliens:'Fabricator bench with an arm and holo orders.',kaijin:'Low master\'s bench and lacquer tool board.'},{aliens:'Fabricator bench'});
S('assay','guildhall.assay_table','Assay table','2 Iron Ingot → 2 Commissions · Unskilled','A table with a balance and stacks of ingots that grow with size.','2 stacks → 3 → raised, 4 → 5 → 6.','Aliens: scanner ring.','Aliens: scanner glow.',{dwarves:'Brass balance.',aliens:'Assay scanner: spinning ring and readout.',kaijin:'Pearl scales: bronze beam with shell pans.'},{aliens:'Assay scanner',kaijin:'Pearl scales'});
S('weaponrack','warhall.weapon_rack','Weapon rack','Spear + Wooden Shield → 3 Glory · Unskilled','One rack of spears, swords, shields and bows that lengthens, and turns double-sided from size 3.','Short → longer → double-sided → longer → longest.','None.','Aliens: glow rail.',{dwarves:'Oak frame with brass caps.',aliens:'Arms locker: stadium pylons, glowing rail.',kaijin:'Trident rack: torii ends.'},{aliens:'Arms locker',kaijin:'Trident rack'});
S('sparring','warhall.sparring_ring','Sparring ring','2 Planks + Rope → 2 Glory · Unskilled','A ring with a training dummy that grows; a second dummy from size 3.','Small ring → bigger → + 2nd dummy → bigger → biggest.','None.','Aliens: energy barrier.',{dwarves:'Roped square on sand with octagonal posts.',aliens:'Combat ring: hover disc and energy barrier bands.',kaijin:'Sand ring: clay dohyo with a rope circle; a hanging roof from size 4.'},{aliens:'Combat ring',kaijin:'Sand ring'});
DESIGN.saw.ws='carpentry';


/* ---------- organic arrangement: centre the machine, scatter goods and dressing around it ---------- */
Kit.prototype.defer=function(t){(this.deferred||(this.deferred=[])).push(t);};
Object.assign(GOOD,{chips:(k,x,z)=>k.prop('chips',x,0,z,.06),marver:(k,mx,mz)=>{const t=bench(k,.5,.38,mx,mz,.45);k.box(.36,.015,.24,'metal',mx,t,mz);for(let i=0;i<3;i++)k.rod(.008,.62,'darkmetal',mx+.05,t+.02,mz-.08+i*.08,'x');k.act(k.sph(.03,'molten',mx+.36,t+.03,mz));k.sprite('glow',k.col('fire'),mx+.36,t+.03,mz,.15,.15,{opacity:.7,flicker:.3});}});
const SZG={marver:[.32,.2,0],planks:[.29,.16,.13],logs:[.26,.2,0],bricks:[.14,.14,.21],clay:[.22,.17,0],pots:[.15,.12,0],coal:[.15,.13,0],basket:[.13,.13,0],fibre:[.13,.13,0],berries:[.13,.13,0],glowcaps:[.13,.13,0],herbs:[.13,.13,0],crate:[.16,.13,.16],rack:[.22,.09,0],stone:[.15,.11,.33],rubble:[.15,.12,0],ore:[.14,.11,0],ingots:[.2,.06,0],sacks:[.15,.08,0],bolts:[.15,.06,0],spools:[.15,.1,0],books:[.15,.1,0],paper:[.13,.1,.11],glass:[.15,.09,0],bread:[.15,.11,0],weapons:[.16,.07,0],gems:[.13,.09,0],flowers:[.07,.07,0],barrel:[.13,.13,.3],sand:[.16,.16,0],tools:[.15,.07,0],candles:[.13,.08,0],mugs:[.15,.1,0],gold:[.13,.09,0],lenses:[.13,.09,0],plates:[.13,.09,0],coils:[.17,.06,0],cogs:[.13,.09,0],crystals:[.13,.09,0],jars:[.15,.09,0],chips:[.1,.04,0]};
const STACK=new Set(['sacks','books','paper','spools','candles','jars','gems','gold','lenses','cogs','crystals','mugs','bread','tools','pots','bolts','glass','plates']);
function hashStr(t){let h=7;for(const c of t)h=(h*31+c.charCodeAt(0))|0;return Math.abs(h)+1;}
function arrange(k,n,W,D,key){
 const main=new THREE.Group();while(k.root.children.length)main.add(k.root.children[0]);k.root.add(main);main.updateMatrixWorld(true);
 const bb=new THREE.Box3(),tb=new THREE.Box3();main.traverse(o=>{if(o.isMesh){if(!o.geometry.boundingBox)o.geometry.computeBoundingBox();tb.copy(o.geometry.boundingBox).applyMatrix4(o.matrixWorld);bb.union(tb);}});
 const hw=W/2-.03,hd=D/2-.03;let M={x0:-.1,x1:.1,z0:-.1,z1:.1};
 if(!bb.isEmpty()){const fit=(a0,a1,h)=>{const c=-(a0+a1)/2;return a1-a0>2*h?c:Math.max(-h-a0,Math.min(h-a1,c));};const sx=fit(bb.min.x,bb.max.x,hw),sz=fit(bb.min.z,bb.max.z,hd);main.position.set(sx,0,sz);M={x0:bb.min.x+sx,x1:bb.max.x+sx,z0:bb.min.z+sz,z1:bb.max.z+sz};}
 const r=rng(hashStr(key+k.race+n)),placed=[];
 const gapM=(x,z,ex,ez)=>Math.hypot(Math.max(M.x0-(x+ex),(x-ex)-M.x1,0),Math.max(M.z0-(z+ez),(z-ez)-M.z1,0));
 const inM=(x,z,ex,ez,tol)=>x+ex>M.x0+tol&&x-ex<M.x1-tol&&z+ez>M.z0+tol&&z-ez<M.z1-tol;
 const put=(f,x,y,z,rot)=>{const g=new THREE.Group();g.position.set(x,y,z);g.rotation.y=rot;k.root.add(g);const prev=k.cur;k.cur=g;f();k.cur=prev;return g;};
 const spot=(hx,hz,maxD,j,tol)=>{let best=null;for(let i=0;i<90;i++){const rot=(r()<.5?0:PI/2)+(r()-.5)*.8,c=Math.abs(Math.cos(rot)),sn=Math.abs(Math.sin(rot)),ex=c*hx+sn*hz,ez=sn*hx+c*hz;if(ex>W/2-.03||ez>D/2-.03)continue;
  const x=(r()*2-1)*(W/2-.03-ex),z=(r()*2-1)*(D/2-.03-ez);if(inM(x,z,ex,ez,tol))continue;const dm=gapM(x,z,ex,ez);if(dm>maxD)continue;let near=9,ok=true;
  for(const p of placed){const ox=Math.min(x+ex,p.x+p.ex)-Math.max(x-ex,p.x-p.ex),oz=Math.min(z+ez,p.z+p.ez)-Math.max(z-ez,p.z-p.ez);if(ox>.02&&oz>.02){ok=false;break;}near=Math.min(near,Math.hypot(Math.max(0,-ox),Math.max(0,-oz)));}
  if(!ok)continue;const sc=dm+near*.35+r()*j+(z+ez<M.z0+.05?.22:0);if(!best||sc<best.s)best={x,z,rot,ex,ez,s:sc};}return best;};
 for(const t of (k.deferred||[])){const [hx,hz,top]=SZG[t]||[.15,.12,0];const sup=placed.filter(p=>p.top>0&&!p.stacked);
  if(STACK.has(t)&&sup.length&&r()<.3){const s=sup[Math.floor(r()*sup.length)];put(()=>GOOD[t](k,0,0),s.x+(r()-.5)*.05,s.top,s.z+(r()-.5)*.05,(r()-.5)*1.2);s.stacked=true;continue;}
  const b=spot(hx,hz,9,.14,.04)||spot(hx,hz,9,.1,.12);
  if(!b){if(STACK.has(t)&&sup.length){const s=sup[0];put(()=>GOOD[t](k,0,0),s.x,s.top,s.z,(r()-.5));s.stacked=true;}else k.dropped=(k.dropped||0)+1;continue;}
  put(()=>GOOD[t](k,0,0),b.x,0,b.z,b.rot);placed.push({x:b.x,z:b.z,ex:b.ex,ez:b.ez,top,t});}
 for(let i=0;i<(k.decorN||0);i++){const b=spot(.06,.06,.14,.25,.02);if(!b)continue;placed.push({x:b.x,z:b.z,ex:.06,ez:.06,top:0});
  if(k.race==='dwarves'){if(i%2)put(()=>k.prop('crystal',0,0,0,.17,{c:'#b07cff',glow:'#b07cff'}),b.x,0,b.z,0);else put(()=>k.prop('glowcap',0,0,0,.14,{glow:'#4fe0d0'}),b.x,0,b.z,0);}
  else if(k.race==='aliens')put(()=>k.prop('cloud',0,0,0,.18+.04*(i%2)),b.x,0,b.z,0);
  else put(()=>{if(i%3===0)k.prop('kelp',0,0,0,.42);else if(i%3===1)k.prop('coral',0,0,0,.22);else k.prop('shell',0,0,0,.07);},b.x,0,b.z,0);}}
for(const key of Object.keys(BUILD)){const f=BUILD[key];BUILD[key]=(k,n)=>{f(k,n);arrange(k,n,SZ[n].w,SZ[n].d,key);};}
/* ---------- cost: merge static parts by material, count what is left ---------- */
function kitStats(root){let m=0,t=0,sp=0;const bb=new THREE.Box3(),tb=new THREE.Box3();root.updateMatrixWorld(true);root.traverse(o=>{if(o.isMesh){m++;const g=o.geometry;t+=(g.index?g.index.count:g.attributes.position.count)/3;if(!g.boundingBox)g.computeBoundingBox();tb.copy(g.boundingBox).applyMatrix4(o.matrixWorld);bb.union(tb);}else if(o.isSprite)sp++;});return {m,t:Math.round(t),sp,bb:[bb.min.x,bb.max.x,bb.min.y,bb.max.y,bb.min.z,bb.max.z].map(v=>+v.toFixed(2))};}
function mergeStatic(root,dyn){root.updateMatrixWorld(true);const B=new Map(),kill=[];
 root.traverse(o=>{if(!o.isMesh||Array.isArray(o.material))return;for(let p=o;p&&p!==root;p=p.parent)if(dyn.has(p))return;
  const g=o.geometry.index?o.geometry.toNonIndexed():o.geometry.clone();g.applyMatrix4(o.matrixWorld);
  const b=B.get(o.material)||{geos:[],n:0,own:false};b.geos.push(g);b.n+=g.attributes.position.count;b.own=b.own||!!o.userData.ownMat;B.set(o.material,b);kill.push(o);});
 for(const o of kill){o.parent.remove(o);o.geometry.dispose();}
 for(const [m,b] of B){const pos=new Float32Array(b.n*3),nor=new Float32Array(b.n*3),uv=new Float32Array(b.n*2);let off=0;
  for(const g of b.geos){const c=g.attributes.position.count;pos.set(g.attributes.position.array,off*3);if(g.attributes.normal)nor.set(g.attributes.normal.array,off*3);if(g.attributes.uv)uv.set(g.attributes.uv.array,off*2);off+=c;g.dispose();}
  const G=new THREE.BufferGeometry();G.setAttribute('position',new THREE.BufferAttribute(pos,3));G.setAttribute('normal',new THREE.BufferAttribute(nor,3));G.setAttribute('uv',new THREE.BufferAttribute(uv,2));
  const M=new THREE.Mesh(G,m);M.castShadow=m!==GHOST;M.receiveShadow=true;M.userData.ownMat=b.own;root.add(M);}}

/* ---------- scene ---------- */
const state={ws:'carpentry',st:'saw',race:'dwarves',size:0,worked:true,ghost:false,storey:true};
let renderer,scene,camera,hemi,sun,floor,grid,layer,plights=[],live={spins:[],acts:[],fx:[],flames:[],lights:[],picks:[],stats:{}};
const orbit={theta:.7,phi:1.02,dist:14,tTheta:.7,tPhi:1.02,tDist:14,target:V(0,.35,0),tTarget:V(0,.35,0)};

function textSprite(t1,t2){const c=mkCanvas(512,160),g=c.getContext('2d');g.fillStyle='rgba(15,13,11,.78)';const r=26;g.beginPath();g.moveTo(r,4);g.arcTo(508,4,508,156,r);g.arcTo(508,156,4,156,r);g.arcTo(4,156,4,4,r);g.arcTo(4,4,508,4,r);g.fill();
 g.fillStyle='#fff';g.font='600 52px system-ui,sans-serif';g.textAlign='center';g.fillText(t1,256,70);g.fillStyle='rgba(255,255,255,.7)';g.font='34px system-ui,sans-serif';g.fillText(t2,256,122);
 const s=new THREE.Sprite(new THREE.SpriteMaterial({map:texFrom(c,false),depthWrite:false,transparent:true,fog:false}));s.scale.set(2.1,.66,1);s.userData.ownTex=true;return s;}

function disposeTree(o){o.traverse(c=>{if(c.geometry)c.geometry.dispose();if(c.isSprite){if(c.userData.ownTex)c.material.map.dispose();c.material.dispose();}if(c.userData.ownMat)c.material.dispose();});}

function applyEnv(){const e=RACES[state.race].env;scene.background=new THREE.Color(e.bg);scene.fog=new THREE.Fog(e.bg,16,42);scene.userData.fogF=e.fog||[1.4,3.2];hemi.color.set(e.sky);hemi.groundColor.set(e.ground);hemi.intensity=e.hemiI;sun.color.set(e.sun);sun.intensity=e.sunI;
 const t=texFor(e.ft).clone();t.needsUpdate=true;t.repeat.set(60,60);if(floor.material.map)floor.material.map.dispose();floor.material.map=t;floor.material.color.set(e.floor);floor.material.needsUpdate=true;grid.material.color.setHex(e.grid);}

function rebuild(){disposeTree(layer);layer.clear();live={spins:[],acts:[],fx:[],flames:[],lights:[],picks:[],stats:{}};
 const sizes=state.size?[state.size]:[1,2,3,4,5];const gap=1.3;const tot=sizes.reduce((a,n)=>a+SZ[n].w,0)+gap*(sizes.length-1);let cx=-tot/2;
 for(const n of sizes){const {w,d}=SZ[n];const x=cx+w/2;cx+=w+gap;const k=new Kit(state.race,state.ghost);BUILD[state.st](k,n);const A=kitStats(k.root);k.root.updateMatrixWorld(true);mergeStatic(k.root,new Set([...k.spins.map(q=>q.o),...k.acts]));live.stats[n]={A,B:kitStats(k.root)};const g=new THREE.Group();g.position.x=x;g.add(k.root);layer.add(g);
  const fp=new THREE.Mesh(new THREE.PlaneGeometry(w,d),new THREE.MeshBasicMaterial({color:'#f0a64a',transparent:true,opacity:.1,depthWrite:false}));fp.rotation.x=-PI/2;fp.position.y=.004;fp.userData.ownMat=true;fp.userData.size=n;g.add(fp);live.picks.push(fp);
  const pts=[];for(let i=0;i<=w;i++)pts.push(V(i-w/2,.006,-d/2),V(i-w/2,.006,d/2));for(let j=0;j<=d;j++)pts.push(V(-w/2,.006,j-d/2),V(w/2,.006,j-d/2));
  const ln=new THREE.LineSegments(new THREE.BufferGeometry().setFromPoints(pts),new THREE.LineBasicMaterial({color:'#f0a64a',transparent:true,opacity:.55}));ln.userData.ownMat=true;g.add(ln);
  const sb=new THREE.LineSegments(new THREE.EdgesGeometry(new THREE.BoxGeometry(w,1,d)),new THREE.LineDashedMaterial({color:'#ffffff',dashSize:.06,gapSize:.05,transparent:true,opacity:.35}));sb.computeLineDistances();sb.position.y=.5;sb.visible=state.storey;sb.userData.ownMat=true;sb.userData.storey=true;g.add(sb);
  if(!state.size){const nm=DESIGN[state.st].races[state.race].sizes[n-1];const ts=textSprite(nm,`Size ${n} · ${w}×${d}`);ts.position.set(0,1.45,0);g.add(ts);}
  for(const key of['spins','acts','fx','flames','lights'])live[key].push(...k[key]);}
 scene.updateMatrixWorld(true);
 plights.forEach((p,j)=>{const L=live.lights[j];if(L){L.a.getWorldPosition(p.position);p.color.set(L.color);p.userData.base=L.i;p.distance=L.dist;}else p.userData.base=0;});
 applyActive();window.__live=live;
 const W=state.size?SZ[state.size].w:tot,asp=innerWidth/innerHeight,mob=asp<1?Math.min(2.2,1.1/asp):1;orbit.tDist=(state.size?2.6+W*.95:Math.max(11,tot*1.25))*mob;if(!state.size){orbit.tTheta=Math.round((orbit.tTheta-.12)/TAU)*TAU+.12;orbit.tPhi=.92;}orbit.tTarget.set(0,state.size?.38:.5,0);}
function applyActive(){const on=state.worked&&!state.ghost;for(const o of live.acts)o.visible=on;}

function init(){const cv=document.getElementById('c');renderer=new THREE.WebGLRenderer({canvas:cv,antialias:true});renderer.setPixelRatio(Math.min(devicePixelRatio,2));renderer.outputEncoding=THREE.sRGBEncoding;renderer.toneMapping=THREE.ACESFilmicToneMapping;renderer.toneMappingExposure=1.05;renderer.shadowMap.enabled=true;renderer.shadowMap.type=THREE.PCFSoftShadowMap;
 scene=new THREE.Scene();camera=new THREE.PerspectiveCamera(38,1,.05,200);hemi=new THREE.HemisphereLight();sun=new THREE.DirectionalLight();sun.position.set(6,11,8);sun.castShadow=true;sun.shadow.mapSize.set(2048,2048);
 Object.assign(sun.shadow.camera,{left:-13,right:13,top:13,bottom:-13,near:1,far:40});sun.shadow.bias=-.0004;sun.shadow.normalBias=.02;scene.add(hemi,sun,sun.target);
 for(let i=0;i<6;i++){const p=new THREE.PointLight('#fff',0,2.5,2);p.userData.base=0;scene.add(p);plights.push(p);}
 floor=new THREE.Mesh(new THREE.PlaneGeometry(60,60),new THREE.MeshStandardMaterial({roughness:.95}));floor.rotation.x=-PI/2;floor.receiveShadow=true;scene.add(floor);
 grid=new THREE.GridHelper(60,60,0x000000,0x000000);grid.material.transparent=true;grid.material.opacity=.12;grid.position.y=.002;scene.add(grid);
 layer=new THREE.Group();scene.add(layer);
 const resize=()=>{const w=innerWidth,h=innerHeight;renderer.setSize(w,h,false);camera.aspect=w/h;if(w>820)camera.setViewOffset(w,h,180,0,w,h);else camera.setViewOffset(w,h,0,h*.2,w,h);camera.updateProjectionMatrix();};addEventListener('resize',resize);resize();
 const ptr=new Map();let moved=0,pinch=0;
 cv.addEventListener('pointerdown',e=>{cv.setPointerCapture(e.pointerId);ptr.set(e.pointerId,{x:e.clientX,y:e.clientY});moved=0;if(ptr.size===2){const [a,b]=[...ptr.values()];pinch=Math.hypot(a.x-b.x,a.y-b.y);}});
 cv.addEventListener('pointermove',e=>{const p=ptr.get(e.pointerId);if(!p)return;const dx=e.clientX-p.x,dy=e.clientY-p.y;p.x=e.clientX;p.y=e.clientY;moved+=Math.abs(dx)+Math.abs(dy);
  if(ptr.size===1){orbit.tTheta-=dx*.006;orbit.tPhi=Math.min(1.45,Math.max(.2,orbit.tPhi-dy*.006));}else if(ptr.size===2){const [a,b]=[...ptr.values()];const nd=Math.hypot(a.x-b.x,a.y-b.y);if(pinch)orbit.tDist=Math.min(40,Math.max(1.5,orbit.tDist*pinch/nd));pinch=nd;}});
 const up=e=>{if(ptr.has(e.pointerId)&&ptr.size===1&&moved<6&&!state.size)pick(e);ptr.delete(e.pointerId);pinch=0;};cv.addEventListener('pointerup',up);cv.addEventListener('pointercancel',e=>{ptr.delete(e.pointerId);pinch=0;});
 cv.addEventListener('wheel',e=>{e.preventDefault();orbit.tDist=Math.min(40,Math.max(1.5,orbit.tDist*(1+e.deltaY*.0012)));},{passive:false});
 const ray=new THREE.Raycaster();function pick(e){const m=new THREE.Vector2(e.clientX/innerWidth*2-1,-(e.clientY/innerHeight)*2+1);ray.setFromCamera(m,camera);const h=ray.intersectObjects(live.picks)[0];if(h){state.size=h.object.userData.size;syncUI();rebuild();renderInfo();}}
 let last=performance.now();
 function frame(now){const dt=Math.min(.05,(now-last)/1000);last=now;const t=now/1000;
  const s=1-Math.pow(.001,dt);orbit.theta+=(orbit.tTheta-orbit.theta)*s;orbit.phi+=(orbit.tPhi-orbit.phi)*s;orbit.dist+=(orbit.tDist-orbit.dist)*s;orbit.target.lerp(orbit.tTarget,s);
  const o=orbit;camera.position.set(o.target.x+o.dist*Math.sin(o.phi)*Math.sin(o.theta),o.target.y+o.dist*Math.cos(o.phi),o.target.z+o.dist*Math.sin(o.phi)*Math.cos(o.theta));camera.lookAt(o.target);
  const ff=scene.userData.fogF;scene.fog.near=o.dist*ff[0];scene.fog.far=o.dist*ff[1];const on=state.worked&&!state.ghost;
  if(on)for(const sp of live.spins)sp.o.rotation[sp.axis]+=sp.speed*dt;
  for(const sp of live.flames){const u=sp.userData;const f=1+u.flick*(.12*Math.sin(t*13+u.seed)+.08*Math.sin(t*29+u.seed*2));sp.scale.set(u.w*(1.5-f*.5),u.h*f,1);sp.material.opacity=u.base*(.85+.15*Math.sin(t*17+u.seed));}
  if(on)for(const f of live.fx){const o2=f.o,n=o2.n,dr=o2.drift??.05;for(let i=0;i<n;i++){const q=t/o2.life+i/n+f.seed,ph=q%1,cyc=Math.floor(q),age=ph*o2.life;const r1=hash(i*13.1+cyc*7.7+f.seed),r2=hash(i*3.3+cyc*1.9+f.seed*2),r3=hash(i*5.7+cyc*4.1);
   const sp=f.parts[i];sp.position.set((r1-.5)*o2.spread+o2.vel[0]*age+(r2-.5)*dr*age,(r3-.5)*o2.spread*.5+o2.vel[1]*age-.5*(o2.g||0)*age*age,(r2-.5)*o2.spread+o2.vel[2]*age+(r1-.5)*dr*age);
   const sc=o2.size[0]+(o2.size[1]-o2.size[0])*ph;sp.scale.set(sc,sc,1);sp.material.opacity=(o2.opacity??1)*Math.sin(ph*PI);}}
  if(WTEX)WTEX.offset.y+=dt*1.6;
  plights.forEach((p,j)=>{p.intensity=on?p.userData.base*(.85+.15*Math.sin(t*11+j*2)):0;});
  renderer.render(scene,camera);requestAnimationFrame(frame);}
 requestAnimationFrame(frame);}

/* ---------- UI ---------- */
function seg(id,items,get,set){const el=document.getElementById(id);el.innerHTML=items.map(([v,l])=>`<button data-v="${v}">${l}</button>`).join('');el.addEventListener('click',e=>{const b=e.target.closest('button');if(!b)return;set(b.dataset.v);syncUI();});}
function stationButtons(){const w=WS.find(x=>x[0]===state.ws);document.getElementById('sSt').innerHTML=w[2].map(k=>`<button data-v="${k}">${DESIGN[k].tab}</button>`).join('');document.getElementById('sWs').value=state.ws;syncUI();}
function syncUI(){for(const [id,val] of [['sSt',state.st],['sRa',state.race],['sSz',String(state.size)]])document.querySelectorAll('#'+id+' button').forEach(b=>b.setAttribute('aria-pressed',b.dataset.v===val));}
function costLine(){const n=state.size||5,c=live.stats[n];if(!c)return '';return `<h3>Model cost, size ${n}</h3><p>${c.B.m} draw calls after merging static parts (from ${c.A.m} parts) · ${c.A.t.toLocaleString()} triangles · ${c.A.sp} sprites</p>`;}
function renderInfo(){const D=DESIGN[state.st],R=D.races[state.race],n=state.size;
 const sizeLine=n?`Size ${n} · ${R.sizes[n-1]} · ${SZ[n].w}×${SZ[n].d} tiles`:'All five sizes, side by side';
 document.getElementById('infoBody').innerHTML=`<div class="id">${D.id}</div><h2>${R.name}${R.sug===1?' <span style="font-size:13px;color:var(--mut);font-weight:400">(suggested name)</span>':''}</h2><div class="sub">${RACES[state.race].label} · ${sizeLine}</div>
 <p class="rec">${D.recipe}</p><h3>What it is</h3><p>${D.neutral}</p><h3>${RACES[state.race].label} look</h3><p>${R.look}</p><h3>Shape language</h3><p>${TROPE[state.race]}</p>
 <h3>Across the sizes</h3>${Array.isArray(D.grow)?'':'<p>'+D.grow+'</p>'}<ol>${R.sizes.map((nm,i)=>`<li class="${n===i+1?'cur':''}"><b>${nm}</b> (${SZ[i+1].w}×${SZ[i+1].d})${Array.isArray(D.grow)?': '+D.grow[i]:''}</li>`).join('')}</ol>${costLine()}
 <h3>Animation layers</h3><p><b>Spinners:</b> ${D.spin}</p><p><b>Active while worked:</b> ${D.active}</p>
 <p class="note">${R.sug?'Names marked or listed here are suggestions. ':''}One machine per placement, always under one storey (the dashed box). Small things are painted sprites: bottles, flasks, jars, herbs, tools, lanterns, pots, signs, gauges, kelp, coral, clouds and glowcaps. Fire, smoke, bubbles, runes and holograms are sprites too. Textures are generated in code.</p>`;}

function start(){document.getElementById('load').remove();init();
 seg('sSt',[],null,v=>{state.st=v;rebuild();renderInfo();});const wsEl=document.getElementById('sWs');wsEl.innerHTML=WS.map(w=>`<option value="${w[0]}">${w[1]}</option>`).join('');wsEl.addEventListener('change',()=>{state.ws=wsEl.value;state.st=WS.find(w=>w[0]===state.ws)[2][0];stationButtons();rebuild();renderInfo();});stationButtons();
 seg('sRa',Object.entries(RACES).map(([k,v])=>[k,v.label]),null,v=>{state.race=v;applyEnv();rebuild();renderInfo();});
 seg('sSz',[['0','All 5'],['1','1'],['2','2'],['3','3'],['4','4'],['5','5']],null,v=>{state.size=+v;rebuild();renderInfo();});
 document.getElementById('tW').addEventListener('change',e=>{state.worked=e.target.checked;applyActive();});
 document.getElementById('tG').addEventListener('change',e=>{state.ghost=e.target.checked;rebuild();});
 document.getElementById('tS').addEventListener('change',e=>{state.storey=e.target.checked;layer.traverse(o=>{if(o.userData.storey)o.visible=state.storey;});});
 const info=document.getElementById('info');document.getElementById('tgInfo').addEventListener('click',()=>info.classList.toggle('closed'));if(innerWidth<=820)info.classList.add('closed');
 syncUI();applyEnv();rebuild();renderInfo();}
window.__ks=kitStats;window.__ms=mergeStatic;window.__dbg={Kit,BUILD,SZ,DESIGN,RACES,SHARED,WS,SPR,TEX,GEN,texFor,waterTex,TROPE};if(window.__TEST__)window.__API__={Kit,BUILD,SZ,RACES,DESIGN};
else if(window.THREE)start();else document.getElementById('load').textContent='The 3D library could not load. Check your connection and reload.';
}
