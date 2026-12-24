/*
quickjs-emscripten:
The MIT License

quickjs-emscripten copyright (c) 2019-2024 Jake Teton-Landis

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.


quickjs:
QuickJS Javascript Engine

Copyright (c) 2017-2021 Fabrice Bellard
Copyright (c) 2017-2021 Charlie Gordon

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL
THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
The MIT License

quickjs-emscripten copyright (c) 2019-2024 Jake Teton-Landis

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
The MIT License

quickjs-emscripten copyright (c) 2019-2024 Jake Teton-Landis

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
Copyright (c) 2013-2019 Ivan Nikulin (ifaaan@gmail.com, https://github.com/inikulin)

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
Copyright (c) Felix Böhm
All rights reserved.

Redistribution and use in source and binary forms, with or without modification, are permitted provided that the following conditions are met:

Redistributions of source code must retain the above copyright notice, this list of conditions and the following disclaimer.

Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following disclaimer in the documentation and/or other materials provided with the distribution.

THIS IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS,
EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
*/
(()=>{var z=Object.freeze({html:2097152,nodes:512,attributes:48,depth:24,text:65536,storage:8192,draws:256,timers:32,images:8,imagePixels:1048576,canvases:4,canvasPixels:589824}),me=new Set("main section article header footer nav div span p h1 h2 h3 h4 ul ol li strong em b i small pre code br hr button label form input textarea select option canvas img a table caption thead tbody tfoot tr th td dl dt dd figure figcaption blockquote mark progress meter".split(" ")),Me=new Set(["id","class","style","title","alt","href","width","height","placeholder","type","value","name","disabled","checked","selected","maxlength","hidden","scope","colspan","rowspan","min","max","step","aria-label","aria-live","aria-pressed"]),ye=t=>typeof t=="string"&&(Me.has(t)||/^data-[a-z][a-z0-9-]{0,40}$/.test(t)),ne=Object.freeze({fillRect:4,clearRect:4,strokeRect:4,beginPath:0,closePath:0,moveTo:2,lineTo:2,rect:4,quadraticCurveTo:4,bezierCurveTo:6,arc:6,ellipse:8,fill:0,stroke:0,fillText:3,strokeText:3}),oe=t=>typeof t=="string"&&!/\s/.test(t)&&(/^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.dl$/.test(t)||/^[a-z0-9](?:[a-z0-9-]{0,30}[a-z0-9])?\.sites\.dl$/.test(t)),te=t=>typeof t=="string"&&/^(?:#[\da-f]{3,4}|#[\da-f]{6}|#[\da-f]{8}|black|white|red|green|blue|gray|yellow|orange|purple|transparent|navy|teal)$/i.test(t),we=t=>typeof t=="string"&&/^(?:[89]|[1-5]\d|6[0-4])px (?:sans-serif|serif|monospace)$/.test(t),je=new Map([...["color","background-color","border-color"].map(t=>[t,te]),...["width","height","min-width","min-height","max-width","max-height","gap","padding","padding-top","padding-bottom","padding-left","padding-right","margin","margin-top","margin-bottom","margin-left","margin-right","border-width","border-radius","font-size","line-height"].map(t=>[t,s=>/^(?:0|(?:\d|[1-9]\d|[1-5]\d\d)px|(?:\d|[1-9]\d|100)%|auto)$/.test(s)]),["display",t=>/^(?:block|inline|inline-block|flex|grid|inline-grid|none)$/.test(t)],["flex-direction",t=>/^(?:row|column|row-reverse|column-reverse)$/.test(t)],["flex-wrap",t=>/^(?:wrap|nowrap)$/.test(t)],["justify-content",t=>/^(?:start|end|center|space-between|space-around)$/.test(t)],["align-items",t=>/^(?:start|end|center|stretch)$/.test(t)],["text-align",t=>/^(?:left|right|center|justify)$/.test(t)],["font-weight",t=>/^(?:normal|bold|[1-9]00)$/.test(t)],["font-style",t=>/^(?:normal|italic)$/.test(t)],["font-family",t=>/^(?:sans-serif|serif|monospace)$/.test(t)],["border-style",t=>/^(?:solid|dashed|dotted|none)$/.test(t)],["white-space",t=>/^(?:normal|pre|pre-wrap)$/.test(t)],["overflow",t=>/^(?:hidden|clip|auto|visible)$/.test(t)],["text-overflow",t=>/^(?:ellipsis|clip)$/.test(t)],["overflow-wrap",t=>/^(?:anywhere|break-word|normal)$/.test(t)],["box-sizing",t=>/^(?:border-box|content-box)$/.test(t)],["object-fit",t=>/^(?:contain|cover|fill|scale-down)$/.test(t)],["opacity",t=>/^(?:0|1|0?\.\d{1,2}|1\.0{1,2})$/.test(t)],["aspect-ratio",t=>/^(?:[1-9]\d?)(?:\s*\/\s*[1-9]\d?)?$/.test(t)],["flex-grow",t=>/^[0-6]$/.test(t)],["flex-shrink",t=>/^[0-6]$/.test(t)],["align-self",t=>/^(?:auto|start|end|center|stretch)$/.test(t)],["row-gap",t=>/^(?:0|[1-9]\d?px)$/.test(t)],["column-gap",t=>/^(?:0|[1-9]\d?px)$/.test(t)],["grid-template-columns",t=>/^(?:(?:[1-6]fr|auto)(?:\s+(?:[1-6]fr|auto)){0,5}|repeat\([1-6],\s*(?:1fr|minmax\(0,\s*1fr\))\))$/.test(t)],["grid-column",t=>/^span [1-6]$/.test(t)],["text-decoration",t=>/^(?:none|underline|line-through)$/.test(t)]]);function se(t){let s=[];if(typeof t!="string"||t.length>4096)return s;for(let l of t.split(";")){let a=l.indexOf(":");if(a<0)continue;let c=l.slice(0,a).trim().toLowerCase(),f=l.slice(a+1).trim();je.get(c)?.(f)&&s.push([c,f])}return s}function Oe(t){if(typeof t!="string"||t.length>256)return[];let s=[],l=t.split(",");if(l.length>8)return[];for(let a of l){let c=[],f=!1;for(let T of a.replace(/\s*>\s*/g," > ").trim().split(/\s+/)){if(T===">"){if(!c.length||f)return[];f=!0;continue}let A=/^(\*|[a-z][a-z0-9]*)?((?:[.#][a-z_][\w-]{0,39}){0,4})$/i.exec(T);if(!T||!A||c.length>=4)return[];let w="",p=[];for(let E of A[2].match(/[.#][\w-]+/g)||[])if(E[0]===".")p.push(E.slice(1));else{if(w)return[];w=E.slice(1)}c.push({tag:A[1]?.toLowerCase()||"",id:w,classes:p,direct:f}),f=!1}if(f||!c.length)return[];s.push(c)}return s}function be(t,s){let l=[!0];for(let a=s.length-1;a>=0;a--){let c=s[a],f=l;l=[];let T=a===s.length-1,A=!1,w=!1;for(let p=0;p<(T?1:t.length);p++){A||=!!f[p-1];let E=T||(s[a+1].direct?f[p-1]:A),S=t[p],q=!!E&&!!S&&(!c.tag||c.tag==="*"||c.tag===S.tag)&&(!c.id||c.id===S.id)&&c.classes.every(R=>S.classes.includes(R));l.push(q),w||=q}if(!w)return!1}return!0}function xe(t){let s=[];if(typeof t!="string"||t.length>8192)return s;let l=t.replace(/\/\*[\s\S]*?\*\//g,"").split("}");for(let a of l.slice(0,64)){let c=a.split("{");if(c.length!==2)continue;let[f,T]=c,A=se(T);if(A.length)for(let w of Oe(f))s.push([w,A])}return s}function ae(t){if(typeof t!="string"||new TextEncoder().encode(t).length>z.storage)return null;try{let s=JSON.parse(t);return!s||typeof s!="object"||Array.isArray(s)?null:Object.values(s).every(l=>typeof l=="string")?s:null}catch{return null}}var Re=new URL("guest-worker.js",document.currentScript.src).href,ve=new CSSStyleSheet;ve.replaceSync(`
  :host { display: block; min-width: 0; min-height: 0; flex: 1; overflow: auto; contain: layout paint; }
  .surface { min-height: 100%; padding: 12px; box-sizing: border-box; overflow-wrap: anywhere; outline: none; }
  canvas, img { display: block; max-width: 100%; object-fit: contain; }
  canvas { touch-action: none; }
  /* The drawing buffer stays at its authored resolution. Only its CSS box
     changes, so hit testing continues to use the same canvas coordinates. */
  .surface.game { height: 100%; padding: 8px 12px; min-height: 146px; background: #101f30; color: #eef6ff; }
  .surface.game > main { height: 100%; container-type: size; }
  .surface.game > main > main {
    display: grid !important; height: 100%; gap: 5px 12px !important;
    grid-template-columns: minmax(0, 1fr) auto; grid-template-rows: auto auto minmax(0, 1fr);
  }
  .surface.game :is(h1, p) { margin: 0; align-self: center; line-height: 1.3; }
  .surface.game h1 { font-size: 17px; }
  .surface.game p:first-of-type { font-size: 13px; color: #b4cde1; grid-row: 2; }
  .surface.game p:last-of-type { grid-area: 1 / 2; text-align: right; font-size: 13px; }
  .surface.game button {
    grid-area: 2 / 2; justify-self: end; padding: 4px 10px; cursor: pointer;
    color: #b6eaff; background: #193550; border: 1px solid #39678c; border-radius: 5px;
  }
  .surface.game button:hover { color: white; background: #245174; }
  .surface.game canvas {
    grid-area: 3 / 1 / 4 / -1; place-self: center; min-width: 0; min-height: 0;
    width: auto; height: 100%; max-height: calc((100cqw - 2px) / var(--game-aspect));
    box-sizing: border-box;
  }
  @container (max-width: 490px) or (max-height: 290px) {
    .surface.game > main > main { grid-template-rows: auto minmax(0, 1fr); gap: 4px !important; }
    .surface.game :is(h1, p:first-of-type) { display: none; }
    .surface.game p:last-of-type { grid-area: 1 / 1; text-align: left; }
    .surface.game button { grid-area: 1 / 2; font-size: 12px; }
    .surface.game canvas { grid-row: 2; }
  }
  input, textarea, select, button { max-width: 100%; font: inherit; }
  a[role=link] { color: #479fea; text-decoration: underline; cursor: pointer; }
  :focus-visible { outline: 2px solid #479fea; outline-offset: 2px; }
`);var Ae=new Set(["click","mousemove","mousedown","mouseup","keydown","keyup","input","change","submit","focusout","pointerdown","pointermove","pointerup","pointercancel"]),ke=new Map([["moveTo",1],["lineTo",1],["arc",2],["ellipse",2],["rect",4],["quadraticCurveTo",1],["bezierCurveTo",1],["closePath",1]]);function V(t,s){return typeof t=="string"?t.slice(0,s):""}function _(t,s,l){return/^\d{1,4}$/.test(t||"")?Math.max(1,Math.min(Number(t),l)):s}function Pe(t,s){let l=new DataView(t.buffer);if(s==="image/png"){if(t.length<33||l.getUint32(0)!==2303741511||l.getUint32(4)!==218765834||l.getUint32(8)!==13||l.getUint32(12)!==1229472850)return null;let a=8;for(;a+12<=t.length;){let c=l.getUint32(a),f=l.getUint32(a+4);if(c>t.length-a-12||f===1633899596||f===1717785676||f===1717846356||f===1229472850&&a!==8)return null;if(a+=c+12,f===1229278788)return c===0&&a===t.length?[l.getUint32(16),l.getUint32(20)]:null}}else if(t.length>4&&l.getUint16(0)===65496)for(let a=2;a+4<=t.length;){if(t[a++]!==255)return null;for(;t[a]===255;)a++;if(a+3>t.length)return null;let c=t[a++],f=l.getUint16(a);if(f<2||a+f>t.length)return null;if(c===192||c===193||c===194)return f>=8?[l.getUint16(a+5),l.getUint16(a+3)]:null;if(c===218||c===217)return null;a+=f}return null}function qe(t,s){if(typeof t!="string"||t.length>768*1024)return null;let l=/^data:(image\/(?:png|jpeg));base64,([A-Za-z0-9+/]+={0,2})$/.exec(t);if(!l)return null;let[a,c,f]=l,T=Uint8Array.fromBase64?Uint8Array.fromBase64(f):Uint8Array.from(atob(f),E=>E.charCodeAt(0)),A=Pe(T,c);if(!A)return null;let[w,p]=A;return w<1||p<1||w>1024||p>1024||s.remaining<w*p?null:(s.remaining-=w*p,URL.createObjectURL(new Blob([T],{type:c})))}function Be(t,{html:s,save:l="{}",onSave:a,onLink:c,onError:f,muted:T=!0}){let A=document.createElement("div");A.className="lagoon-guest",A.style.minHeight="100%",t.replaceChildren(A);let w=A.attachShadow({mode:"closed"});w.adoptedStyleSheets=[ve];let p=document.createElement("div");p.className="surface",p.tabIndex=0,w.append(p);let E=new Map,S=new WeakMap,q=new WeakMap,R=[],le=[],D,K,re,H,Z,ie=!1,J=0,W=!1,ce=!0,L=!1,M=!1,C,X=new Set,U=[];function G(){if(clearTimeout(H),H=void 0,Z===void 0)return;let e=Z;Z=void 0,a?.(e)}function Q(){for(let e of X)try{e.stop()}catch{}X.clear()}function fe(){if(!L){L=!0,clearTimeout(re),clearTimeout(K),D?.terminate(),document.removeEventListener("visibilitychange",de),Q(),C&&C.close().catch(()=>{});for(let e of R)e&&URL.revokeObjectURL(e);E.clear(),A.remove(),G()}}function B(e){L||(fe(),f?.(e))}function Te(){L||M||(M=!0,w.activeElement?.blur(),U.splice(0,U.length,{id:0,type:"blur"}),clearTimeout(K),Q(),G())}function Ee(){L||!M||(M=!1,J=performance.now(),ee())}function Se(e){T=!!e,T&&Q()}let $e={dispose:fe,pause:Te,resume:Ee,mute:Se};function ue(e,n){ie=!0,re=setTimeout(()=>B("time"),n),D.postMessage(e)}function ee(){clearTimeout(K),!(L||M||ie||!W||document.hidden||!ce&&!U.length)&&(K=setTimeout(()=>{if(document.hidden)return;let e=performance.now();ue({type:"step",delta:Math.min(120,e-J),input:U.splice(0,24)},400),J=e},Math.max(0,34-(performance.now()-J))))}function de(){J=performance.now(),document.hidden?(U.splice(0,U.length,{id:0,type:"blur"}),clearTimeout(K),Q(),G()):ee()}document.addEventListener("visibilitychange",de);function Ne(e,n,m,o,b,g){let i=new Map;if(!Array.isArray(m)||m.length>z.attributes)throw Error("attributes");for(let r of m){if(!Array.isArray(r)||!ye(r[0])||typeof r[1]!="string"||r[1].length>4096)throw Error("attribute");i.set(r[0],r[1])}let h=S.get(e);h.guestId=i.get("id"),h.link=n==="a"&&oe(i.get("href"))?i.get("href"):null,n==="a"&&(h.link?(e.role="link",e.tabIndex=0):(e.removeAttribute("role"),e.removeAttribute("tabindex")));for(let r of["title","alt","placeholder","name","aria-label"])i.has(r)?e.setAttribute(r,V(i.get(r),256)):e.removeAttribute(r);for(let r of["disabled","selected","hidden"])r in e&&(e[r]=i.has(r));for(let[r,u]of[["aria-live",["off","polite","assertive"]],["aria-pressed",["true","false","mixed"]]])u.includes(i.get(r))?e.setAttribute(r,i.get(r)):e.removeAttribute(r);if(n==="th"&&(["row","col","rowgroup","colgroup"].includes(i.get("scope"))?e.scope=i.get("scope"):e.removeAttribute("scope")),(n==="td"||n==="th")&&(e.colSpan=_(i.get("colspan"),1,16),e.rowSpan=_(i.get("rowspan"),1,16)),n==="meter"||n==="progress"||n==="input")for(let r of["min","max","step"]){let u=i.get(r);/^-?\d{1,6}(?:\.\d{1,3})?$/.test(u||"")&&(r!=="step"||Number(u)>0)?e.setAttribute(r,u):e.removeAttribute(r)}if(n==="button"&&(e.type=i.get("type")==="submit"?"submit":"button"),n==="input"){let r=i.get("type");e.type=["text","number","checkbox","radio","button","submit"].includes(r)?r:"text"}if((n==="textarea"||n==="input")&&(e.maxLength=_(i.get("maxlength"),256,2048),e.type!=="radio"&&e.removeAttribute("name")),n==="img"||n==="canvas"){let r=_(i.get("width"),n==="canvas"?300:256,1024),u=_(i.get("height"),n==="canvas"?150:256,576);(e.width!==r||e.height!==u)&&(e.width=r,e.height=u,q.delete(e))}let k=[{tag:n,id:i.get("id")||"",classes:i.get("class")?.split(/\s+/).filter(Boolean)||[]},...g],$=JSON.stringify([i.get("style"),k]);if($!==h.style){h.style=$,e.style.cssText="";for(let[r,u]of le)if(be(k,r))for(let[y,j]of u)e.style.setProperty(y,j);for(let[r,u]of se(i.get("style")))e.style.setProperty(r,u)}if("checked"in e&&(typeof b=="boolean"||!h.initialized)&&(e.checked=typeof b=="boolean"?b:i.has("checked")),n==="meter"||n==="progress"){let r=o??i.get("value");/^-?\d{1,6}(?:\.\d{1,3})?$/.test(r||"")?e.setAttribute("value",r):e.removeAttribute("value")}else if("value"in e&&n!=="select"&&(typeof o=="string"||!h.initialized)){let r=V(o??i.get("value"),2048);e.value!==r&&(e.value=r)}return h.initialized=!0,{attrs:i,trail:k}}function ze(e){let n=new Set,m={canvases:0,characters:0};function o(k,$,r){if(!Array.isArray(k)||k.length!==8||$>z.depth||n.size>=z.nodes)throw Error("node");let[u,y,j,I,P,N,v,x]=k;if(!Number.isInteger(u)||u<1||u>z.nodes||n.has(u)||typeof I!="string"||!Array.isArray(P)||!Array.isArray(j)||j.length>z.attributes||v!==null&&(typeof v!="string"||v.length>2048)||x!==null&&typeof x!="boolean")throw Error("node");if(y!=="#text"&&!me.has(y))throw Error("tag");m.characters+=I.length;for(let O of j)m.characters+=V(O?.[1],4097).length;if(m.characters>z.text)throw Error("text");if(y==="canvas"&&++m.canvases>z.canvases)throw Error("canvas");n.add(u);let d=E.get(u);d||(d=y==="#text"?document.createTextNode(""):document.createElement(y),E.set(u,d),S.set(d,{id:u,tag:y,link:null,text:null,asset:-1,initialized:!1}));let F=S.get(d);if(y!==F.tag)throw Error("tag");if(y==="#text"){if(P.length)throw Error("text");return d.data!==I&&(d.data=I),d}let{attrs:ge,trail:Le}=Ne(d,y,j,v,x,r);y==="img"&&Number.isInteger(N)&&N>=0&&N<R.length&&N!==F.asset&&(F.asset=N,R[N]&&(d.src=R[N]));let Y=[];I&&(F.text??=document.createTextNode(""),F.text.data!==I&&(F.text.data=I),Y.push(F.text));for(let O of P)Y.push(o(O,$+1,Le));for(let O=0;O<Y.length;O++){let he=Y[O];d.childNodes[O]!==he&&d.insertBefore(he,d.childNodes[O]??null)}for(;d.childNodes.length>Y.length;)d.lastChild.remove();return y==="select"&&(typeof v=="string"||ge.has("value"))&&(d.value=V(v??ge.get("value"),2048)),d}let b=o(e,0,[]);p.firstChild!==b&&p.replaceChildren(b);let g=b.firstElementChild,i=g?.children[3],h=b.childElementCount===1&&g?.tagName==="MAIN"&&g.childElementCount===5&&i.tagName==="CANVAS"&&S.get(i)?.guestId==="screen"&&S.get(g.children[2])?.guestId==="score"&&S.get(g.children[4])?.guestId==="restart";p.classList.toggle("game",h),h&&p.style.setProperty("--game-aspect",String(i.width/i.height));for(let[k,$]of E)n.has(k)||($.remove(),E.delete(k))}function Ue(e){if(!Array.isArray(e)||e.length>z.draws)throw Error("draw");for(let n of e){if(!Array.isArray(n)||n.length!==8)throw Error("draw");let[m,o,b,g,i,h,k,$]=n;if(!Object.hasOwn(ne,o)||!Array.isArray(k)||k.length!==ne[o])throw Error("draw");if(!Array.isArray($)||$.length!==6)throw Error("draw state");let[r,u,y,j,I,P]=$;if(!Array.isArray(P)||P.length!==6||!P.every((x,d)=>Number.isFinite(x)&&Math.abs(x)<=(d<4?8:4096)))throw Error("transform");let N=E.get(m);if(N?.tagName!=="CANVAS")continue;for(let x=0;x<k.length;x++){let d=k[x];if(x===0&&(o==="fillText"||o==="strokeText")){if(typeof d!="string"||d.length>256)throw Error("draw")}else if(o==="arc"&&x===5||o==="ellipse"&&x===7){if(typeof d!="boolean")throw Error("draw")}else if(!Number.isFinite(d)||Math.abs(d)>4096||(o==="arc"&&x===2||o==="ellipse"&&(x===2||x===3))&&d<0)throw Error("draw")}let v=N.getContext("2d");if(o==="beginPath"&&q.set(N,0),ke.has(o)){let x=(q.get(N)||0)+ke.get(o);if(x>256)throw Error("path");q.set(N,x)}v.fillStyle=te(b)?b:"#000",v.strokeStyle=te(g)?g:"#000",v.lineWidth=Number.isFinite(i)&&i>=1&&i<=32?i:1,v.font=we(h)?h:"12px sans-serif",v.globalAlpha=Number.isFinite(r)&&r>=0&&r<=1?r:1,v.textAlign=["start","end","left","right","center"].includes(u)?u:"start",v.textBaseline=["top","hanging","middle","alphabetic","ideographic","bottom"].includes(y)?y:"alphabetic",v.lineCap=["butt","round","square"].includes(j)?j:"butt",v.lineJoin=["miter","round","bevel"].includes(I)?I:"miter",v.setTransform(...P),v[o](...k)}}function Ce(e){if(!Array.isArray(e)||e.length>4)throw Error("sound");if(!(T||M||document.hidden||C?.state!=="running"))for(let n of e){if(!Array.isArray(n))throw Error("sound");let[m,o,b]=n;if(!n.every(Number.isFinite)||!(m>=80&&m<=1600&&o>=.02&&o<=.35&&b>=0&&b<=1)||X.size>=8)continue;let g=C.createOscillator(),i=C.createGain(),h=C.currentTime;g.frequency.value=m,i.gain.setValueAtTime(0,h),i.gain.linearRampToValueAtTime(b*.06,h+.01),i.gain.linearRampToValueAtTime(0,h+o),g.connect(i).connect(C.destination),X.add(g),g.onended=()=>{X.delete(g),g.disconnect(),i.disconnect()},g.start(h),g.stop(h+o)}}function Ie({data:e}){if(!L){if(clearTimeout(re),ie=!1,e.type==="error"){B(e.reason);return}try{if(e.type!=="frame"||typeof e.message!="string"||e.message.length>256*1024)throw Error("frame");if(e.presentation&&!W){let{styles:m,images:o}=e.presentation;if(!Array.isArray(o)||o.length>z.images||!Array.isArray(m)||m.length>8)throw Error("presentation");le=m.flatMap(xe).slice(0,64);let b={remaining:z.imagePixels};for(let g of o)try{R.push(qe(g,b))}catch{R.push(null)}}let n=JSON.parse(e.message);if(n.tree!==null&&ze(n.tree),Ue(n.draws),Ce(n.notes),n.save!==null){if(!ae(n.save))throw Error("storage");Z=n.save,M?G():H===void 0&&(H=setTimeout(G,150))}W||(J=performance.now()),ce=n.active===!0||e.queuedJobs===!0,W=!0,ee()}catch{B("frame")}}}function pe(e,n=!1){let m=w.activeElement!==null;if(!e.isTrusted&&!n||L||M||!W||!Ae.has(e.type)||(e.type==="submit"&&e.preventDefault(),!m&&e.type!=="focusout")||e.ctrlKey||e.metaKey||e.altKey||e.key==="Tab")return;let o=e.target,b=S.get(o),g=e.type==="keydown"||e.type==="keyup";if(e.type==="click"||e.type==="keydown"&&e.key==="Enter"&&!e.repeat){let u=o.closest("a"),y=u&&S.get(u)?.link;if(y&&oe(y)){e.preventDefault(),c?.(y);return}}if(g&&!["INPUT","BUTTON","TEXTAREA","SELECT"].includes(o.tagName)&&[" ","ArrowDown","ArrowUp","ArrowLeft","ArrowRight"].includes(e.key)&&e.preventDefault(),(e.type==="click"||e.type==="keydown")&&e.stopPropagation(),!T&&(e.type==="click"||e.type==="keydown"))try{C??=new AudioContext,C.state==="suspended"&&C.resume().catch(()=>{})}catch{}let i=o.getBoundingClientRect(),h=typeof e.clientX=="number",k=o.tagName==="CANVAS"&&i.width?o.width/i.width:1,$=o.tagName==="CANVAS"&&i.height?o.height/i.height:1,r={id:b?.id??0,type:e.type==="focusout"?"blur":e.type,key:V(e.key,32),code:V(e.code,32),repeat:!!e.repeat,x:h?Math.round((e.clientX-i.left)*k):0,y:h?Math.round((e.clientY-i.top)*$):0,button:e.button??0,value:"value"in o?V(o.value,2048):null,checked:"checked"in o?o.checked:null,pointerId:Number.isSafeInteger(e.pointerId)?e.pointerId:0,pointerType:["mouse","pen","touch"].includes(e.pointerType)?e.pointerType:"",buttons:Number.isInteger(e.buttons)&&e.buttons>=0&&e.buttons<=31?e.buttons:0};(e.type==="mousemove"||e.type==="pointermove")&&U.at(-1)?.type===e.type&&U.at(-1).pointerId===r.pointerId?U[U.length-1]=r:U.length<24&&U.push(r),ee()}window.lagoonSelects?.install(w,e=>{for(let n of["input","change"])pe({target:e,type:n},!0)}),p.addEventListener("pointerdown",e=>{e.isTrusted&&!M&&!e.target.closest("input,button,textarea,select,a")&&p.focus()}),p.addEventListener("submit",e=>e.preventDefault());for(let e of Ae)p.addEventListener(e,pe);return queueMicrotask(()=>{if(!L){if(typeof s!="string"||new TextEncoder().encode(s).length>z.html||!ae(l)){B("format");return}try{D=new Worker(Re),D.addEventListener("message",Ie),D.addEventListener("error",()=>B("worker")),D.addEventListener("messageerror",()=>B("worker")),ue({type:"open",html:s,save:l},4500)}catch{B("worker")}}}),$e}window.lagoonGuest=Object.freeze({start:Be});})();
