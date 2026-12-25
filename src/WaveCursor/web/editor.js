// Cursor editor from osu!wave src/cursor.js, src/icons.js and src/surface.js,
// Copyright (c) 2026 tohrumeow, MIT License. The player bridge is replaced by WebView2 messages:
// the app owns skins, settings and the Windows session; this page draws and reports changes.
(()=>{
  const root=document.documentElement
  const byId=id=>document.getElementById(id)
  const host=window.chrome&&window.chrome.webview
  const send=(type,data)=>{if(host)host.postMessage(Object.assign({type},data||{}))}
  const clamp=n=>Math.min(1,Math.max(0,n))

  // ------------------------------------------------------------ motion
  // What appears on the page slides in a little and fades in; what goes just goes, so nothing waits for an animation
  // and the window's height changes once. [hidden] is always the truth, and a stopped animation leaves the end state.
  // Times come from the style sheet, where reduced motion makes them 1 ms. Not for the cursor preview.
  const motion=name=>parseFloat(getComputedStyle(root).getPropertyValue(name))||0
  const entering=new WeakMap()
  function enter(el,x=0,y=0,time='--normal'){
    if(entering.has(el))entering.get(el).cancel()
    const duration=motion(time)
    if(duration<=1||!el.checkVisibility())return
    entering.set(el,el.animate([{opacity:0,transform:'translate('+x+'px,'+y+'px)',offset:0}],
      {duration,easing:getComputedStyle(root).getPropertyValue('--ease').trim()}))
  }
  // Shows or hides; animates only when that is a change, so it can be called on every slider step.
  function reveal(el,on,x=0,y=-4){
    if(el.hidden===!on)return
    el.hidden=!on
    if(on)enter(el,x,y)
  }
  // Sets a text and animates it if it is a new one, not the same with other numbers.
  function say(el,text,x=0,y=-3){
    const words=s=>s.replace(/\d+/g,'')
    const fresh=words(el.textContent)!==words(text)
    if(el.textContent!==text)el.textContent=text
    if(text&&fresh)enter(el,x,y)
  }

  // src/icons.js
  // gear: Feather "settings" (MIT).
  // save: Feather "save" (MIT), a floppy disk.
  // palette: Lucide "palette" (ISC), its paint dots drawn as round-capped points.
  const shapes={close:'M6 6L18 18M6 18L18 6',
    save:'M19 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11l5 5v11a2 2 0 0 1-2 2zM17 21v-8H7v8M7 3v5h8',
    gear:'M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33H9a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82V9a1.65 1.65 0 0 0 1.51 1H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z',palette:'M12 22a1 1 0 0 1 0-20 10 9 0 0 1 10 9 5 5 0 0 1-5 5h-2.25a1.75 1.75 0 0 0-1.4 2.8l.3.4a1.75 1.75 0 0 1-1.4 2.8zM13.5 6.5h.01M17.5 10.5h.01M6.5 12.5h.01M8.5 7.5h.01',folder:'M2 6Q2 4 4 4H9L12 7H20Q22 7 22 9V18Q22 20 20 20H4Q2 20 2 18ZM3 10H21',back:'M15 5l-7 7 7 7'}
  document.querySelectorAll('[data-icon]').forEach(el=>{
    el.insertAdjacentHTML('afterbegin','<svg aria-hidden="true" viewBox="0 0 24 24" data-shape="'+el.dataset.icon+'"><path d="'+shapes[el.dataset.icon]+'"/></svg>')
    if(el.title&&!el.textContent.trim())el.setAttribute('aria-label',el.title)
  })

  // src/surface.js: a single tiled noise layer for the grain.
  const tile=document.createElement('canvas')
  tile.width=tile.height=192
  const brush=tile.getContext('2d')
  const noise=brush.createImageData(192,192)
  for(let i=0;i<noise.data.length;i+=4){
    const value=Math.random()*255
    noise.data[i]=noise.data[i+1]=noise.data[i+2]=value
    noise.data[i+3]=255
  }
  brush.putImageData(noise,0,0)
  root.style.setProperty('--paper','url('+tile.toDataURL()+')')

  async function load(url){
    const img=new Image()
    img.src=url
    await img.decode()
    return img
  }

  // ------------------------------------------------------------ look
  // The same steps, in the same order, as CursorRenderer.Render(art, size, look) in the app, so the
  // preview matches Windows: draw inside the padding, mirror, recolour, outline or shadow, fade.
  const round=v=>Math.floor(v+.5)
  const byte=v=>Math.max(0,Math.min(255,Math.floor(v*255+.5)))
  // Hue (degrees), saturation and brightness (−100…100 %) of one straight-alpha RGBA pixel, in place.
  function adjustPixel(d,i,hue,sat,bright){
    const r=d[i]/255,g=d[i+1]/255,b=d[i+2]/255
    const max=Math.max(r,g,b),min=Math.min(r,g,b)
    let l=(max+min)/2,c=max-min,h=0,s=0
    if(c>0){
      s=c/(1-Math.abs(2*l-1))
      h=max===r?(g-b)/c%6:max===g?(b-r)/c+2:(r-g)/c+4
      h=((h*60+hue)%360+360)%360
      s=Math.min(1,Math.max(0,s*(1+sat/100)))
    }
    const k=bright/100
    l=k>0?l+(1-l)*k:l*(1+k)
    c=(1-Math.abs(2*l-1))*s
    const x=c*(1-Math.abs(h/60%2-1)),m=l-c/2
    const [r1,g1,b1]=h<60?[c,x,0]:h<120?[x,c,0]:h<180?[0,c,x]:h<240?[0,x,c]:h<300?[x,0,c]:[c,0,x]
    d[i]=byte(r1+m);d[i+1]=byte(g1+m);d[i+2]=byte(b1+m)
  }
  function adjust(d,hue,sat,bright){
    if(!(hue%360)&&!sat&&!bright)return
    for(let i=0;i<d.length;i+=4)if(d[i+3])adjustPixel(d,i,hue,sat,bright)
  }
  const pink=[255,128,171]
  function tint(hue){
    const d=[...pink,255]
    adjustPixel(d,0,hue,0,0)
    return 'rgb('+d[0]+','+d[1]+','+d[2]+')'
  }
  function edgeUnder(d,n,pad,kind){
    const under=new Float64Array(n*n)
    if(kind===3){
      const moved=new Float64Array(n*n)
      for(let y=pad;y<n;y++)for(let x=pad;x<n;x++)moved[y*n+x]=d[((y-pad)*n+x-pad)*4+3]/255
      const r=Math.max(1,pad>>1)
      for(let y=0;y<n;y++)for(let x=0;x<n;x++){
        let sum=0,count=0
        for(let dy=-r;dy<=r;dy++)for(let dx=-r;dx<=r;dx++){
          const yy=y+dy,xx=x+dx
          if(yy>=0&&yy<n&&xx>=0&&xx<n)sum+=moved[yy*n+xx]
          count++
        }
        under[y*n+x]=sum/count*.55
      }
    }else{
      const reach=pad*pad+pad
      for(let y=0;y<n;y++)for(let x=0;x<n;x++){
        let best=0
        for(let dy=-pad;dy<=pad&&best<1;dy++)for(let dx=-pad;dx<=pad;dx++){
          const yy=y+dy,xx=x+dx
          if(dx*dx+dy*dy>reach||yy<0||yy>=n||xx<0||xx>=n)continue
          best=Math.max(best,d[(yy*n+xx)*4+3]/255)
        }
        under[y*n+x]=best
      }
    }
    const shade=kind===2?245:kind===1?18:0
    for(let p=0,i=0;p<under.length;p++,i+=4){
      const a=d[i+3]/255,u=under[p]*(1-a),total=a+u
      if(total<=0)continue
      for(let ch=0;ch<3;ch++)d[i+ch]=byte((d[i+ch]/255*a+shade/255*u)/total)
      d[i+3]=byte(total)
    }
  }
  const plain=look=>!look||(!(look.hue%360)&&!look.saturation&&!look.brightness&&look.opacity>=100&&!look.edge&&!look.mirror)
  const padOf=(size,look)=>look&&look.edge?Math.max(1,round(size/16)):0
  const hot=(size,f)=>round((size-1)*f)
  // Pixel hotspot for a point given as a fraction of the original (unmirrored, unpadded) image.
  function hotX(size,x,look){const p=padOf(size,look);return p+hot(size-2*p,look&&look.mirror?1-x:x)}
  function hotY(size,y,look){const p=padOf(size,look);return p+hot(size-2*p,y)}
  function visibleCheck(pixels){
    let visible=0
    for(let i=3;i<pixels.length;i+=4)if(pixels[i]>40&&++visible>=3)return
    throw Error('Invisible cursor')
  }
  function draw(img,size,middle){
    const canvas=document.createElement('canvas')
    canvas.width=canvas.height=size
    const ctx=canvas.getContext('2d',{willReadFrequently:true})
    const ratio=size/Math.max(img.naturalWidth||img.width,img.naturalHeight||img.height)
    function put(bitmap,scale){
      const w=(bitmap.naturalWidth||bitmap.width)*scale,h=(bitmap.naturalHeight||bitmap.height)*scale
      ctx.drawImage(bitmap,(size-w)/2,(size-h)/2,w,h)
    }
    put(img,ratio)
    if(middle)put(middle.img,ratio*middle.ratio)
    return ctx
  }
  function render(img,size,middle,look){return renderCanvas(img,size,middle,look).toDataURL()}
  function renderCanvas(img,size,middle,look){
    if(plain(look)){
      const ctx=draw(img,size,middle)
      visibleCheck(ctx.getImageData(0,0,size,size).data)
      return ctx.canvas
    }
    const p=padOf(size,look),inner=size-2*p
    const drawn=draw(img,inner,middle).getImageData(0,0,inner,inner).data
    visibleCheck(drawn)
    const canvas=document.createElement('canvas')
    canvas.width=canvas.height=size
    const ctx=canvas.getContext('2d')
    const out=ctx.createImageData(size,size),d=out.data
    for(let y=0;y<inner;y++)for(let x=0;x<inner;x++){
      const from=(y*inner+(look.mirror?inner-1-x:x))*4,to=((y+p)*size+x+p)*4
      d[to]=drawn[from];d[to+1]=drawn[from+1];d[to+2]=drawn[from+2];d[to+3]=drawn[from+3]
    }
    adjust(d,look.hue||0,look.saturation||0,look.brightness||0)
    if(look.edge)edgeUnder(d,size,p,look.edge)
    if(look.opacity<100)for(let i=3;i<d.length;i+=4)d[i]=round(d[i]*look.opacity/100)
    visibleCheck(d)
    ctx.putImageData(out,0,0)
    return canvas
  }
  // The colour a person would call the cursor's colour: the strongest 45° hue band when at least 2 % of the
  // visible pixels are clearly coloured, else the light or dark part, whichever covers more.
  // Same steps as CursorRenderer.MainColour in the app.
  function mainColour(d){
    const bins=new Float64Array(24)
    let visible=0,coloured=0
    const read=i=>{
      const r=d[i]/255,g=d[i+1]/255,b=d[i+2]/255,max=Math.max(r,g,b),c=max-Math.min(r,g,b)
      let bin=-1
      if(c>=.25){
        let h=max===r?(g-b)/c%6:max===g?(b-r)/c+2:(r-g)/c+4
        h=(h*60%360+360)%360
        bin=Math.min(23,Math.floor(h/15))
      }
      return {r,g,b,c,bin,light:(max+Math.min(r,g,b))/2>=.5}
    }
    for(let i=0;i<d.length;i+=4){
      const a=d[i+3]/255
      if(a<.16)continue
      visible+=a
      const p=read(i)
      if(p.bin<0)continue
      coloured+=a
      bins[p.bin]+=a*p.c
    }
    if(!visible)return 0xff80ab
    let sum=[0,0,0,0]
    if(coloured>=visible*.02){
      let best=0,bestScore=-1
      for(let k=0;k<24;k++){
        const score=bins[(k+23)%24]+bins[k]+bins[(k+1)%24]
        if(score>bestScore){bestScore=score;best=k}
      }
      for(let i=0;i<d.length;i+=4){
        const a=d[i+3]/255
        if(a<.16)continue
        const p=read(i)
        if(p.bin<0)continue
        const off=(p.bin-best+24)%24
        if(off>1&&off<23)continue
        const w=a*p.c
        sum[0]+=p.r*w;sum[1]+=p.g*w;sum[2]+=p.b*w;sum[3]+=w
      }
    }else{
      const light=[0,0,0,0],dark=[0,0,0,0]
      for(let i=0;i<d.length;i+=4){
        const a=d[i+3]/255
        if(a<.16)continue
        const p=read(i),part=p.light?light:dark
        part[0]+=p.r*a;part[1]+=p.g*a;part[2]+=p.b*a;part[3]+=a
      }
      sum=light[3]>=dark[3]?light:dark
    }
    return byte(sum[0]/sum[3])<<16|byte(sum[1]/sum[3])<<8|byte(sum[2]/sum[3])
  }
  // Where the drawing is centred, as hotspot fractions: the middle of its solid pixels (alpha ≥ 50 %), so a glow
  // on one side doesn't pull it over. Skins often sit a little off the middle of their image.
  // Same steps as CursorRenderer.VisualCentre in the app (on the 128 px image, rounded to 4 places).
  const centres=new WeakMap()
  function visualCentre(img){
    if(centres.has(img))return centres.get(img)
    const n=128,d=draw(img,n).getImageData(0,0,n,n).data
    let centre={x:.5,y:.5}
    for(const floor of [128,1]){
      let sx=0,sy=0,total=0
      for(let y=0;y<n;y++)for(let x=0;x<n;x++){
        const a=d[(y*n+x)*4+3]
        if(a<floor)continue
        sx+=x*a;sy+=y*a;total+=a
      }
      if(total){centre={x:Math.round(sx/total/(n-1)*1e4)/1e4,y:Math.round(sy/total/(n-1)*1e4)/1e4};break}
    }
    centres.set(img,centre)
    return centre
  }
  function centreOf(s,img){return s.image?visualCentre(img):{x:.5,y:.5}}
  function isCentred(s,img){
    const c=centreOf(s,img)
    return !s.corner&&Math.abs(s.x-c.x)<1e-3&&Math.abs(s.y-c.y)<1e-3
  }
  const hex=rgb=>'#'+rgb.toString(16).padStart(6,'0')
  const lookOf=s=>({hue:s.hue||0,saturation:s.saturation||0,brightness:s.brightness||0,opacity:s.opacity==null?100:s.opacity,edge:s.edge||0,mirror:!!s.mirror})
  const builtin=load('assets/cursor.svg')

  // ------------------------------------------------------------ trail, click effect and press feedback (preview area only)
  // The same curves as CursorTrail in the helper: 32 strength levels, newest strongest.
  const LEVELS=32
  const path=[]
  let mark,canvas,trailState,texture,frame=0,press,pressed,release,pressState,trailLook
  const shiftedTextures=new Map()
  function overlay(name,layer){
    const el=document.createElement('div')
    el.className=name
    el.setAttribute('aria-hidden','true')
    layer.append(el)
    return el
  }
  function place(el,x,y){
    el.style.transform='translate3d('+x+'px,'+y+'px,0)'
  }
  function clearTrail(){
    if(frame)cancelAnimationFrame(frame)
    frame=0
    path.length=0
    if(mark)mark.remove()
    mark=canvas=trailState=trailLook=null
  }
  function clearPress(){
    clearTimeout(release)
    if(pressed)pressed.classList.remove('wavePressed')
    if(press)press.remove()
    press=pressed=pressState=null
    if(lastTry)showGhost(lastTry)
  }
  function resetPointer(){
    clearTrail()
    clearPress()
  }
  const trailHue=s=>s.trailColour===1?s.trailHue||0:s.hue||0
  function levelHue(s,level){return trailHue(s)+(s.trailColour===2?Math.round((1-level/LEVELS)*480):0)}
  // Dots and ribbon: the cursor's main colour when matching it, else osu!wave's pink with its hue turned.
  const cursorColour=s=>hex(s.mainColour==null?0xff80ab:s.mainColour)
  const levelColour=(s,level)=>s.trailColour?tint(levelHue(s,level)):cursorColour(s)
  // The trail options turned into what drawTrail needs, once per state.
  function trailSetup(s){
    if(trailLook&&trailLook.state===s)return trailLook
    const textured=!!s.tail&&(s.trailStyle||0)===0
    const colours=[],hues=[]
    for(let level=1;level<=LEVELS;level++){hues[level]=levelHue(s,level);colours[level]=levelColour(s,level)}
    return trailLook={state:s,textured,ribbon:s.trailStyle===2,colours,hues,
      width:s.size*(textured?.65:.21)*s.trailWidth/100,opacity:(s.trailOpacity||100)/100,fade:s.trailFade||2}
  }
  // The skin's trail texture with its hue turned, cached per hue.
  function textureFor(hue){
    const key=((hue%360)+360)%360
    if(!key)return texture
    let shifted=shiftedTextures.get(key)
    if(!shifted){
      const ctx=draw(texture,64)
      const image=ctx.getImageData(0,0,64,64)
      adjust(image.data,key,0,0)
      ctx.putImageData(image,0,0)
      shiftedTextures.set(key,shifted=ctx.canvas)
    }
    return shifted
  }
  // Chromium darkens the soft, semi-transparent pixels of CSS cursors on Windows (a glow shrinks to a thin
  // halo), so the preview hides the pointer and draws the cursor image under it, the way Windows will.
  // Sizes are physical pixels, like the real cursor: CSS pixels divided by the display scale.
  const ghost=document.createElement('img')
  ghost.className='tryCursor'
  ghost.alt=''
  ghost.hidden=true
  let lastTry=null
  function showGhost(e){
    lastTry=e
    if(!draft||!draft.preview||pressed){ghost.hidden=true;return}
    const k=1/devicePixelRatio,look=lookOf(draft)
    ghost.style.width=ghost.style.height=draft.size*k+'px'
    const x=hotX(draft.size,draft.x,look),y=hotY(draft.size,draft.y,look)
    // Turned around the middle of the click point's pixel, like CursorResource.Posed.
    ghost.style.transformOrigin=(x+.5)*k+'px '+(y+.5)*k+'px'
    ghost.style.transform='translate3d('+(e.clientX-x*k)+'px,'+(e.clientY-y*k)+'px,0) rotate('+angle+'deg)'
    ghost.hidden=false
  }
  function hideGhost(){
    lastTry=null
    ghost.hidden=true
  }
  function drawTrail(now){
    frame=0
    const life=trailState?trailState.trailLength:145
    while(path.length&&now-path[0].at>life)path.shift()
    if(!path.length||!mark.isConnected)return clearTrail()
    const t=trailSetup(trailState)
    const head=path.at(-1)
    const textured=t.textured&&texture&&texture.complete&&texture.naturalWidth
    const width=textured?t.width:trailState.size*.21*trailState.trailWidth/100
    let left=head.x,right=head.x,top=head.y,bottom=head.y
    for(const p of path){
      left=Math.min(left,p.x);right=Math.max(right,p.x)
      top=Math.min(top,p.y);bottom=Math.max(bottom,p.y)
    }
    left=Math.floor(left-width)
    top=Math.floor(top-width)
    // Grow in small blocks instead of allocating a full-window HiDPI surface.
    const block=n=>Math.ceil(n/128)*128
    const w=block(right-left+width),h=block(bottom-top+width)
    if(canvas.width<w)canvas.width=w
    if(canvas.height<h)canvas.height=h
    place(mark,head.x,head.y)
    place(canvas,left-head.x,top-head.y)
    const ctx=canvas.getContext('2d')
    ctx.clearRect(0,0,canvas.width,canvas.height)
    const levelAt=age=>Math.round(LEVELS*(1-age/life))
    let previous=path[0]
    if(t.ribbon){
      // Drawn solid, then faded as a whole, so overlapping segments don't leave dark joins.
      canvas.style.opacity=Math.min(1,.6*t.opacity)
      ctx.lineCap='round'
      let px=previous.x-left,py=previous.y-top
      for(const p of path){
        const dx=p.x-previous.x,dy=p.y-previous.y
        const steps=Math.max(1,Math.ceil(Math.hypot(dx,dy)/Math.max(1,width*.5)))
        for(let j=1;j<=steps;j++){
          const f=j/steps,age=now-previous.at-(p.at-previous.at)*f
          const nx=previous.x+dx*f-left,ny=previous.y+dy*f-top,level=levelAt(age)
          if(level>0){
            ctx.strokeStyle=t.colours[level]
            ctx.lineWidth=Math.max(1,width*Math.pow(level/LEVELS,t.fade/2))
            ctx.beginPath();ctx.moveTo(px,py);ctx.lineTo(nx,ny);ctx.stroke()
          }
          px=nx;py=ny
        }
        previous=p
      }
    }else{
      canvas.style.opacity=''
      // Evenly spaced along the whole path (PaintStamps), so the refresh rate doesn't change how dense the trail is.
      const spacing=Math.max(1,width*.12)
      for(const p of path){
        const dx=p.x-previous.x,dy=p.y-previous.y
        for(let k=Math.floor(previous.along/spacing)+1;k*spacing<=p.along;k++){
          const f=(k*spacing-previous.along)/(p.along-previous.along)
          const age=now-previous.at-(p.at-previous.at)*f
          const level=levelAt(age)
          if(level<=0)continue
          const strength=level/LEVELS
          const d=width*(.32+.68*strength)
          const x=previous.x+dx*f-left,y=previous.y+dy*f-top
          ctx.globalAlpha=Math.min(1,Math.pow(strength,t.fade)*(textured ? .53:.4)*t.opacity)
          if(textured)ctx.drawImage(textureFor(t.hues[level]),x-d/2,y-d/2,d,d)
          else{
            ctx.fillStyle=t.colours[level]
            ctx.beginPath()
            ctx.arc(x,y,d/2,0,2*Math.PI)
            ctx.fill()
          }
        }
        previous=p
      }
      ctx.globalAlpha=1
    }
    frame=requestAnimationFrame(drawTrail)
  }
  function trail(e,state,layer){
    if(mark&&(trailState!==state||mark.parentNode!==layer))clearTrail()
    if(!mark){
      trailState=state
      mark=overlay('waveTrail',layer)
      canvas=document.createElement('canvas')
      mark.append(canvas)
      place(mark,e.clientX,e.clientY)
      texture=null
      shiftedTextures.clear()
      if(state.tail){
        texture=new Image()
        texture.src=state.tail
      }
    }
    const samples=e.getCoalescedEvents&&e.getCoalescedEvents()
    const now=performance.now()
    for(const sample of samples&&samples.length?samples:[e]){
      const p={x:sample.clientX,y:sample.clientY,at:now+sample.timeStamp-e.timeStamp}
      if(p.x<0||p.y<0||p.x>=innerWidth||p.y>=innerHeight)continue
      // Collapse excess input samples without losing the start of each curve.
      const collapse=path.length>1&&p.at-path.at(-2).at<3
      const from=path.at(collapse?-2:-1)
      p.along=from?from.along+Math.hypot(p.x-from.x,p.y-from.y):0
      if(collapse)path[path.length-1]=p
      else path.push(p)
    }
    if(path.length>256)path.splice(0,path.length-256) // 600 ms at one every 3 ms
    if(!frame)frame=requestAnimationFrame(drawTrail)
  }
  // The click effect, as the helper draws it (PaintRipples in CursorTrail): a ring, pulse, burst or double ring
  // that grows out of the click point and fades over the effect's length. t runs 0..1; s is the cursor size times the effect size.
  function clickColour(s){
    return s.clickColour===2?hex(s.clickRgb):s.clickColour===1?levelColour(s,LEVELS):cursorColour(s)
  }
  const ease=t=>1-(1-t)*(1-t)
  function clickFrame(ctx,kind,t,s,stroke,strength){
    const ring=(r,a)=>{if(a<=0)return;ctx.globalAlpha=Math.min(1,a);ctx.lineWidth=stroke;ctx.beginPath();ctx.arc(0,0,r,0,2*Math.PI);ctx.stroke()}
    if(kind===2){
      ctx.globalAlpha=Math.max(0,(1-t)*.45*strength)
      ctx.beginPath();ctx.arc(0,0,s*.8*ease(t),0,2*Math.PI);ctx.fill()
    }else if(kind===3){
      const e=ease(t),inner=s*.7*e,outer=s*(.3+.4*e)
      ctx.globalAlpha=Math.max(0,(1-t)*.9*strength)
      ctx.lineWidth=stroke*(1-.5*t)
      ctx.lineCap='round'
      ctx.beginPath()
      for(let i=0;i<8;i++){
        const a=i*Math.PI/4,ux=Math.cos(a),uy=Math.sin(a)
        ctx.moveTo(ux*inner,uy*inner);ctx.lineTo(ux*outer,uy*outer)
      }
      ctx.stroke()
    }else{
      ring(s*.8*ease(t),(1-t)*.9*strength)
      if(kind===4&&t>.25){const u=(t-.25)/.75;ring(s*.65*.8*ease(u),(1-u)*.9*strength)}
    }
    ctx.globalAlpha=1
  }
  // Which buttons count as a press, as the helper reads them (ButtonWatch). Browser buttons are already logical.
  const counts=(s,button)=>button===0||(s.buttons!==1&&button===2)||(s.buttons===2&&button===1)
  function ripple(e,state,layer){
    const k=1/devicePixelRatio,dpr=devicePixelRatio
    const s=state.size*(state.clickSize||100)/100,stroke=Math.max(2,s/12)
    const reach=Math.ceil((s*.8+stroke)*k)+1
    const el=overlay('waveRipple',layer)
    const c=document.createElement('canvas')
    c.width=c.height=Math.ceil(2*reach*dpr)
    c.style.cssText='width:'+2*reach+'px;height:'+2*reach+'px;left:-'+reach+'px;top:-'+reach+'px'
    el.append(c)
    place(el,e.clientX,e.clientY)
    const ctx=c.getContext('2d'),colour=clickColour(state),life=state.clickLength||350,start=performance.now()
    const strength=(state.clickOpacity||100)/100
    ctx.strokeStyle=ctx.fillStyle=colour
    const step=now=>{
      const t=Math.max(0,(now-start)/life)
      if(t>=1||!el.isConnected)return el.remove()
      ctx.setTransform(1,0,0,1,0,0)
      ctx.clearRect(0,0,c.width,c.height)
      // Physical pixels, like the real cursor: drawn at the device scale, centred on the click.
      ctx.setTransform(1,0,0,1,c.width/2,c.height/2)
      clickFrame(ctx,state.click,t,s,stroke,strength)
      requestAnimationFrame(step)
    }
    requestAnimationFrame(step)
  }
  function expand(e,state,layer){
    clearPress()
    const img=state.preview
    const k=1/devicePixelRatio,look=lookOf(state)
    const size=img?state.size:26
    const x=(img?hotX(size,state.x,look):round((size-1)*.5))*k,y=(img?hotY(size,state.y,look):round((size-1)*.5))*k,mid=.5*k
    press=overlay('wavePress',layer)
    pressState=state
    const face=document.createElement('i')
    face.style.cssText='width:'+size*k+'px;height:'+size*k+'px;left:-'+x+'px;top:-'+y+'px;transform-origin:'+(x+mid)+'px '+(y+mid)+'px'
    face.style.setProperty('--press',(state.shrink?state.shrinkSize:state.grow?state.growSize:100)/100)
    face.style.rotate=angle+'deg'
    if(img)face.style.backgroundImage='url("'+(ghost.src||img)+'")'
    else{
      press.classList.add('pulse')
      release=setTimeout(clearPress,250)
    }
    press.append(face)
    place(press,e.clientX,e.clientY)
  }
  function pointer(e){
    if(e.pointerType==='touch')return
    const target=e.target
    const state=draft
    if(!state||target.id!=='cursorTry'){
      hideGhost()
      if(mark||press)resetPointer()
      return
    }
    showGhost(e)
    if(!press&&!state.trail&&e.type==='pointermove'){
      if(mark)resetPointer()
      return
    }
    const layer=editor
    if(e.type==='pointerdown'&&(!state.shrink&&!state.grow&&!state.click||counts(state,e.button))){
      expand(e,state,layer)
      if(state.click)ripple(e,state,layer)
    }
    if(press&&(pressState!==state||press.parentNode!==layer))clearPress()
    if(press&&state.preview){
      if(pressed!==target){
        if(pressed)pressed.classList.remove('wavePressed')
        pressed=target
        pressed.classList.add('wavePressed')
        ghost.hidden=true
      }
      place(press,e.clientX,e.clientY)
    }
    if(state.trail&&e.type==='pointermove')trail(e,state,layer)
    else if(!state.trail&&mark)clearTrail()
  }
  document.addEventListener('pointermove',pointer,{passive:true,capture:true})
  document.addEventListener('pointerdown',pointer,{passive:true,capture:true})
  document.addEventListener('pointerup',()=>{
    if(!press||!pressState.preview)return
    press.classList.add('released')
    clearTimeout(release)
    release=setTimeout(clearPress,145)
  },true)
  root.addEventListener('pointerleave',resetPointer)
  for(const name of ['pointerleave','pointercancel','visibilitychange'])document.addEventListener(name,resetPointer)
  window.addEventListener('blur',resetPointer)
  for(const name of ['pointerleave','pointercancel','visibilitychange'])document.addEventListener(name,hideGhost)
  window.addEventListener('blur',hideGhost)

  // ------------------------------------------------------------ editor
  const editor=byId('cursorEditor')
  editor.append(ghost)
  const point=byId('cursorPoint'),target=point.querySelector('i'),pointImg=point.querySelector('img')
  const error=byId('cursorError'),open=byId('cursorImport')
  const test=byId('cursorTest'),keep=byId('cursorKeep'),restore=byId('cursorRestore')
  let draft,bitmap,revision=0,status='off'

  // Sliders with a data-key: how the value reads, its default (double-click) and whether it changes the image.
  const signed=(v,unit)=>(v>0?'+':'')+v+unit
  const sliders={
    hue:{text:v=>signed(v,'°'),reset:0,look:true},
    saturation:{text:v=>signed(v,'%'),reset:0,look:true},
    brightness:{text:v=>signed(v,'%'),reset:0,look:true},
    opacity:{text:v=>v+'%',reset:100,look:true},
    cycle:{text:v=>v?v+' s':'Off',reset:0,look:true},
    spin:{text:v=>v?v+' s':'Off',reset:0,look:true},
    trailHue:{text:v=>signed(v,'°'),reset:0},
    trailLength:{text:v=>v+' ms',reset:145},
    trailWidth:{text:v=>v+'%',reset:100},
    trailOpacity:{text:v=>v+'%',reset:100},
    clickSize:{text:v=>v+'%',reset:100},
    clickLength:{text:v=>v+' ms',reset:350},
    clickOpacity:{text:v=>v+'%',reset:100},
    shrinkSize:{text:v=>v+'%',reset:80},
    growSize:{text:v=>v+'%',reset:130},
  }
  const lookKeys=new Set(['hue','saturation','brightness','opacity','cycle','spin','edge','mirror'])
  const bound=[...document.querySelectorAll('[data-key]')]

  function report(){
    const data={size:draft.size,x:draft.x,y:draft.y,corner:draft.corner,allPointers:!!draft.allPointers,keepText:!!draft.keepText}
    for(const el of bound)data[el.dataset.key]=draft[el.dataset.key]
    data.clickRgb=draft.clickRgb
    data.shrink=!!draft.shrink
    data.grow=!!draft.grow
    send('change',data)
  }
  function progress(el,value){
    el.style.setProperty('--progress',(value-el.min)/(el.max-el.min)*100+'%')
  }
  // Colour cycle and spin preview: the same loop as Motion in the app (which uses fewer frames for very large cursors).
  // Hue frames are drawn when first shown and kept until the cursor changes; turning is left to CSS.
  let motionTimer=0,frames=new Map(),angle=0
  function motionOf(s){
    const cycle=s.cycle*1000,spin=s.spin*1000,loop=Math.max(cycle,spin)
    const hueTurns=cycle?round(loop/cycle):0,spinTurns=spin?round(loop/spin):0
    if(!spin){
      const jiffies=Math.max(1,Math.round(loop*.06/24))
      return {frames:24,jiffies,hueTurns,spinTurns}
    }
    const jiffies=Math.max(2,Math.ceil(loop*.06/(120*Math.min(2,spinTurns))))
    return {frames:Math.max(2,round(loop*.06/jiffies)),jiffies,hueTurns,spinTurns}
  }
  function stopMotion(){clearInterval(motionTimer);motionTimer=0;frames=new Map();angle=0}
  function startMotion(){
    stopMotion()
    if(!draft||!draft.cycle&&!draft.spin)return
    const look=lookOf(draft),state=draft,img=bitmap,m=motionOf(draft),start=performance.now()
    motionTimer=setInterval(()=>{
      if(state!==draft)return stopMotion()
      const frame=Math.floor((performance.now()-start)/(m.jiffies*1000/60))%m.frames
      if(m.hueTurns){
        const hue=Math.floor(360*m.hueTurns*frame/m.frames)%360
        if(!frames.has(hue)){
          const shifted=Object.assign({},look,{hue:look.hue+hue})
          try{frames.set(hue,[render(img,96,null,shifted),render(img,state.size,null,shifted)])}catch{return stopMotion()}
        }
        pointImg.src=frames.get(hue)[0]
        ghost.src=frames.get(hue)[1]
        if(press&&pressState===state)press.firstChild.style.backgroundImage='url("'+ghost.src+'")'
      }
      if(m.spinTurns){
        angle=360*m.spinTurns*frame/m.frames%360
        if(press&&pressState===state)press.firstChild.style.rotate=angle+'deg'
        else if(lastTry)showGhost(lastTry)
      }
    },m.jiffies*1000/60)
  }
  function drawEditor(){
    say(byId('cursorName'),draft.name)
    byId('cursorSize').value=draft.size
    byId('cursorSize').style.setProperty('--progress',(draft.size-16)/112*100+'%')
    byId('cursorValue').textContent=Number((draft.size/64).toFixed(2))+'× · '+draft.size+' px'
    for(const el of bound){
      const key=el.dataset.key,value=draft[key]
      if(el.type==='checkbox')el.checked=!!value
      else if(el.type==='range'){
        el.value=value
        progress(el,value)
        el.nextElementSibling.textContent=sliders[key].text(value)
      }
      else el.value=String(value)
    }
    reveal(byId('cursorTrailHueRow'),draft.trailColour===1)
    for(const row of ['cursorClickColourRow','cursorClickSizeRow','cursorClickLengthRow','cursorClickOpacityRow'])reveal(byId(row),!!draft.click)
    byId('cursorPress').value=draft.shrink?'shrink':draft.grow?'grow':'none'
    reveal(byId('cursorShrinkSizeRow'),!!draft.shrink)
    reveal(byId('cursorGrowSizeRow'),!draft.shrink&&!!draft.grow)
    reveal(byId('cursorButtonsRow'),!!(draft.click||draft.shrink||draft.grow))
    reveal(byId('cursorClickRgbRow'),!!draft.click&&draft.clickColour===2)
    byId('cursorClickRgb').value=hex(draft.clickRgb)
    byId('cursorClickRgbValue').textContent=hex(draft.clickRgb).toUpperCase()
    byId('cursorTrailStyle').options[0].textContent=!draft.tail?'Automatic':draft.image?'Skin trail':'Glow'
    const pointers=!draft.allPointers?'two':draft.keepText?'most':'all'
    byId('cursorPointers').value=pointers
    say(byId('cursorPointersHint'),{two:'Text, busy and resize pointers stay as Windows draws them.',
      most:'Every pointer uses this image except the text cursor, so you can still see where you type.',
      all:'Every pointer uses this image and click point, including text, busy and resize.'}[pointers])
    byId('cursorAnchor').value=draft.corner?'corner':isCentred(draft,bitmap)?'center':'manual'
    const look=lookOf(draft)
    pointImg.src=render(bitmap,96,null,look)
    // The click point, where it lands in the drawn (padded, maybe mirrored) image.
    const pad=padOf(96,look)/96
    target.style.left=(pad+(look.mirror?1-draft.x:draft.x)*(1-2*pad))*100+'%'
    target.style.top=(pad+draft.y*(1-2*pad))*100+'%'
    draft.preview=render(bitmap,draft.size,null,look)
    // "Match cursor" uses the cursor's colour after recolouring, without outline, fading or mirroring, sampled at 32 px like the app.
    try{
      const sample=renderCanvas(bitmap,32,null,Object.assign({},look,{opacity:100,mirror:false,edge:0}))
      draft.mainColour=mainColour(sample.getContext('2d').getImageData(0,0,32,32).data)
    }catch{draft.mainColour=null}
    ghost.src=draft.preview
    if(lastTry)showGhost(lastTry)
    startMotion()
  }
  async function change(state){
    const id=++revision
    const img=await (state.image?load(state.image):builtin)
    if(id!==revision)return
    // Validate the final image even at the smallest selectable size.
    render(img,16,null,lookOf(state))
    const renamed=!draft||draft.name!==state.name
    draft=state
    bitmap=img
    if(renamed)skins.show(draft.name)
    error.hidden=true
    clearTrail()
    drawEditor()
  }
  function showError(text){
    error.textContent=text
    error.hidden=false
    enter(error,0,-3)  // also when it says the same again
  }
  // Apply starts the 15 second check; Keep (with a countdown) confirms it; Revert puts Windows' pointers back.
  let countdown=0,timeLeft=null
  // The Apply/Keep footer belongs to the cursor; on the app Settings screen it shows only while Keep is needed.
  // On Settings it also shows once Pointers is changed there, since that needs Apply.
  let pointersChanged=false
  function syncActions(){
    reveal(document.querySelector('.cursorActions'),view!=='settings'||pointersChanged||status==='trial'||status==='error')
  }
  function update(next,text){
    status=next
    syncActions()  // first: Keep can't take the focus while its row is hidden
    const running=status==='trial'||status==='active'||status==='spawning'
    reveal(test,status!=='trial',0,4)
    reveal(keep,status==='trial',0,4)
    test.textContent=status==='active'?'Applied':status==='spawning'?'Applying…':'Apply'
    test.disabled=running
    restore.disabled=!running||status==='spawning'
    clearInterval(countdown)
    if(timeLeft)timeLeft.cancel()
    if(status==='trial'){
      const end=Date.now()+15000
      const tick=()=>{keep.textContent='Keep · '+Math.max(0,Math.ceil((end-Date.now())/1000))}
      tick()
      countdown=setInterval(tick,250)
      if(motion('--normal')>1)timeLeft=keep.animate({transform:['scaleX(1)','scaleX(0)']},{duration:15000,pseudoElement:'::after'})
      keep.focus()
    }
    const state=byId('cursorState')
    const note=status==='trial'?'Click Keep, or Windows goes back to your previous cursor when the countdown ends.':
      status==='error'?(text||'Pointer error. Check the pointer scheme in Windows mouse settings.'):''
    state.hidden=!note
    say(state,note)
    state.classList.toggle('error',status==='error')
  }
  // A searchable grid of cursors. A picture is asked for when its tile scrolls into view (thumb/… in WebSettingsForm),
  // so a long list costs nothing until it is looked at. One tile is in the tab order; the arrow keys move between them.
  function gallery(id,kind,{empty,pick,open}){
    const box=byId(id),search=byId(id==='cursorSkins'?'cursorSkinSearch':'cursorSavedSearch')
    const note=document.createElement('p')
    let tiles=[],list=0,current=null
    const seen=new IntersectionObserver(entries=>{
      for(const e of entries)if(e.isIntersecting){
        seen.unobserve(e.target)
        const img=e.target.firstChild
        img.onerror=()=>{e.target.classList.add('broken');e.target.title+=' (can’t be read)'}
        img.onload=()=>e.target.classList.add('loaded')
        img.src='thumb/'+kind+'/'+list+'/'+e.target.dataset.index
      }
    },{root:box,rootMargin:'90px'})
    const shown=()=>tiles.filter(t=>!t.hidden)
    function select(tile){
      if(current)current.setAttribute('aria-selected',false)
      current=tile||null
      if(current)current.setAttribute('aria-selected',true)
      tabStop()
    }
    function tabStop(){
      const visible=shown(),stop=visible.includes(current)?current:visible[0]
      for(const t of tiles)t.tabIndex=t===stop?0:-1
    }
    function filter(){
      const words=search.value.toLowerCase().split(/\s+/).filter(Boolean)
      const found=tiles.filter(t=>t.hidden)
      for(const t of tiles)t.hidden=!words.every(w=>t.dataset.name.includes(w))
      const visible=shown()
      for(const t of visible.slice(0,25))if(found.includes(t))enter(t)  // no more than fit in the grid
      note.textContent=tiles.length?'Nothing matches “'+search.value.trim()+'”.':empty
      reveal(note,!visible.length)
      tabStop()
    }
    search.oninput=()=>{filter();box.scrollTop=0}
    search.onkeydown=e=>{
      if(e.key==='Escape'&&search.value){search.value='';filter();e.stopPropagation()}
      else if(e.key==='ArrowDown'&&shown().length){e.preventDefault();shown().find(t=>t.tabIndex===0).focus()}
    }
    box.onkeydown=e=>{
      const visible=shown(),at=visible.indexOf(document.activeElement)
      if(at<0)return
      const columns=getComputedStyle(box).gridTemplateColumns.split(' ').length
      const to={ArrowLeft:at-1,ArrowRight:at+1,ArrowUp:at-columns,ArrowDown:at+columns,Home:0,End:visible.length-1}[e.key]
      if(to===undefined)return
      e.preventDefault()
      const next=visible[Math.max(0,Math.min(visible.length-1,to))]
      for(const t of tiles)t.tabIndex=t===next?0:-1
      next.focus()
    }
    return {
      fill(names,number){
        seen.disconnect()
        const keep=current&&current.dataset.name
        list=number
        current=null
        tiles=names.map((name,index)=>{
          const tile=document.createElement('button'),img=document.createElement('img'),label=document.createElement('span')
          tile.setAttribute('role','option')
          tile.setAttribute('aria-selected',false)
          tile.dataset.index=index
          tile.dataset.name=name.toLowerCase()
          tile.title=label.textContent=name
          img.alt=''
          img.draggable=false
          tile.append(img,label)
          tile.onclick=()=>{select(tile);pick(index)}
          tile.ondblclick=()=>open&&open(index)
          return tile
        })
        box.replaceChildren(...tiles,note)
        select(tiles.find(t=>t.dataset.name===keep))
        filter()
        for(const t of tiles)seen.observe(t)
      },
      /** Selects by index or name, scrolling only the grid; nothing if there is no such tile. */
      show(which){
        const tile=typeof which==='number'?tiles[which]:tiles.find(t=>t.title===which)
        select(tile)
        if(!tile||tile.hidden||!box.offsetHeight)return
        const top=tile.offsetTop-box.offsetTop
        if(top<box.scrollTop||top+tile.offsetHeight>box.scrollTop+box.clientHeight)box.scrollTop=top-box.clientHeight/2+tile.offsetHeight/2
      },
      get index(){return current?Number(current.dataset.index):-1},
      get list(){return list},
    }
  }
  const skins=gallery('cursorSkins','skin',{
    empty:'No osu! skins found. Add your osu! folder, or open an .osk or .png with Choose cursor.',
    pick:index=>send('pick',{index,list:skins.list})})
  const saved=gallery('cursorSaved','saved',{
    empty:'No saved cursors yet. Name the current one below to save it.',
    pick:()=>savedPicked(),
    open:index=>send('load',{index,list:saved.list})})
  function savedPicked(){
    armDelete(false)
    byId('cursorLoad').disabled=byId('cursorDelete').disabled=byId('cursorExportFile').disabled=saved.index<0
  }
  function listSaved(m){
    saved.fill(m.names,m.list)
    savedPicked()
    const hint=byId('cursorSavedHint')
    say(hint,'Saved cursors are also in the tray menu.')
    hint.classList.remove('error')
  }
  function savedError(text){
    const hint=byId('cursorSavedHint')
    say(hint,text)
    hint.classList.add('error')
  }
  function savedNote(m){
    const hint=byId('cursorSavedHint')
    if(m.index>=0){saved.show(m.index);savedPicked()}
    say(hint,m.text)
    hint.classList.remove('error')
  }
  function showHotkey(id,m){
    byId(id).value=m.text||''
    byId(id+'Clear').disabled=!m.text
    const hint=byId('cursorHotkeyHint')
    say(hint,m.error||'They work in any app. Use Ctrl or Alt with a letter, number or F-key.')
    hint.classList.toggle('error',!!m.error)
  }

  if(host)host.addEventListener('message',e=>{
    const m=e.data
    if(m.type==='draft')change(m.draft).catch(()=>showError('Could not load cursor. Choose a skin with cursor.png or a visible PNG up to 1024 × 1024 and 2 MB.'))
    else if(m.type==='skins'){skins.fill(m.skins,m.list);if(draft)skins.show(draft.name)}
    else if(m.type==='status')update(m.state,m.text)
    else if(m.type==='error'){showError(m.text);if(draft)skins.show(draft.name)}
    else if(m.type==='trail'&&draft){draft.trail=m.on;clearTrail();drawEditor()}
    else if(m.type==='startup')showStartup(m)
    else if(m.type==='saved')listSaved(m)
    else if(m.type==='savedError')savedError(m.text)
    else if(m.type==='savedNote')savedNote(m)
    else if(m.type==='hotkey')showHotkey('cursorHotkey',m)
    else if(m.type==='nextHotkey')showHotkey('cursorNextHotkey',m)
    else if(m.type==='update')showUpdate(m)
    else if(m.type==='about')byId('cursorAbout').textContent='wave cursor '+m.version
    else if(m.type==='tour')startTour()
    else if(m.type==='lazer'&&m.on)byId('cursorIntro').textContent+=' For osu!lazer skins, export the skin from lazer (Settings → Skin → Export) and open the .osk.'
  })

  open.onclick=()=>send('open')
  // Drop a .osk or .png anywhere on the window: the app gets the file itself, so it can read the skin around a
  // cursor.png, and checks it like one from Choose cursor.
  const hasFiles=e=>!!e.dataTransfer&&e.dataTransfer.types.includes('Files')
  function dropFile(files){
    if(files.length!==1||!/\.(osk|png)$/i.test(files[0].name))return showError('Drop one .osk or .png file.')
    if(!host||!host.postMessageWithAdditionalObjects)return showError('Dropping files needs a newer WebView2. Use Choose cursor instead.')
    error.hidden=true
    if(view==='settings')show('main')  // the only screen without the preview
    host.postMessageWithAdditionalObjects({type:'drop'},[files[0]])
  }
  // dragover repeats while a file is over the window. A cancelled drag (Esc) may send no dragleave, so the hint also
  // goes when they stop.
  let dropHint=0
  function hintDrop(on){
    clearTimeout(dropHint)
    editor.classList.toggle('dropping',on)
    if(on)dropHint=setTimeout(()=>hintDrop(false),700)
  }
  document.addEventListener('dragover',e=>{
    if(!hasFiles(e))return
    e.preventDefault()
    e.dataTransfer.dropEffect='copy'
    hintDrop(true)
  })
  document.addEventListener('dragleave',e=>{if(!e.relatedTarget)hintDrop(false)})
  document.addEventListener('drop',e=>{
    if(!hasFiles(e))return
    e.preventDefault()
    hintDrop(false)
    dropFile([...e.dataTransfer.files])
  })
  byId('cursorFolder').onclick=()=>send('folder')
  // A changed look is drawn again and checked: one that leaves the cursor nearly invisible is undone.
  function set(key,value){
    if(!draft)return
    const before=draft[key]
    draft[key]=value
    if(lookKeys.has(key)){
      try{render(bitmap,16,null,lookOf(draft))}
      catch{draft[key]=before;drawEditor();return showError('That would make the cursor invisible.')}
      error.hidden=true
    }
    clearTrail()
    drawEditor()
    report()
  }
  byId('cursorSize').oninput=e=>{draft.size=e.target.valueAsNumber;drawEditor();report()}
  for(const el of bound){
    const key=el.dataset.key
    if(el.type==='checkbox')el.onchange=()=>set(key,el.checked)
    else if(el.type==='range'){
      el.oninput=()=>set(key,el.valueAsNumber)
      el.ondblclick=()=>set(key,sliders[key].reset)
    }
    else el.onchange=()=>set(key,Number(el.value))
  }
  // Click a slider's value to type one: Enter or leaving the box sets it (kept in the slider's range), Esc cancels.
  function typeValue(output,range,apply){
    output.title='Click to type a value'
    output.tabIndex=0
    const edit=e=>{
      e.preventDefault()      // not the label's own click, which would move focus to the slider
      e.stopPropagation()
      if(!draft||output.hidden)return
      const box=document.createElement('input')
      box.type='text'
      box.inputMode='numeric'
      box.className='cursorValueEdit'
      box.value=range.dataset.key?draft[range.dataset.key]:draft.size  // exact, even off the slider's step
      box.setAttribute('aria-label',output.parentElement.firstChild.textContent.trim()+' value')
      output.hidden=true
      output.after(box)
      box.focus()
      box.select()
      let done=false
      const finish=commit=>{
        if(done)return
        done=true
        const n=Math.round(parseFloat(box.value.replace(',','.')))
        box.remove()
        output.hidden=false
        if(commit&&Number.isFinite(n))apply(Math.min(Number(range.max),Math.max(Number(range.min),n)))
        output.focus()
      }
      box.onkeydown=e=>{
        e.stopPropagation()   // Esc here cancels the edit, not the window
        if(e.key==='Enter')finish(true)
        else if(e.key==='Escape')finish(false)
      }
      box.onblur=()=>finish(true)
      box.onclick=e=>{e.preventDefault();e.stopPropagation()}
    }
    output.onclick=edit
    output.onkeydown=e=>{if(e.key==='Enter'||e.key===' ')edit(e)}
  }
  typeValue(byId('cursorValue'),byId('cursorSize'),v=>{draft.size=v;drawEditor();report()})
  for(const el of bound)if(el.type==='range')typeValue(el.nextElementSibling,el,v=>set(el.dataset.key,v))
  byId('cursorClickRgb').oninput=e=>set('clickRgb',parseInt(e.target.value.slice(1),16))
  byId('cursorPress').onchange=e=>{
    draft.shrink=e.target.value==='shrink'
    draft.grow=e.target.value==='grow'
    drawEditor()
    report()
  }
  byId('cursorPointers').onchange=e=>{
    draft.allPointers=e.target.value!=='two'
    draft.keepText=e.target.value==='most'
    pointersChanged=true
    syncActions()
    drawEditor()
    report()
  }
  byId('cursorAnchor').onchange=e=>{
    draft.corner=e.target.value==='corner'
    const centre=centreOf(draft,bitmap)
    draft.x=draft.corner?0:centre.x
    draft.y=draft.corner?0:centre.y
    drawEditor()
    report()
  }
  point.onclick=e=>{
    const box=point.getBoundingClientRect(),look=lookOf(draft),pad=padOf(96,look)/96
    const fx=clamp(((e.clientX-box.left)/box.width-pad)/(1-2*pad))
    const centre=centreOf(draft,bitmap)  // a keyboard press (no pointer) centres it
    draft.x=e.detail?(look.mirror?1-fx:fx):centre.x
    draft.y=e.detail?clamp(((e.clientY-box.top)/box.height-pad)/(1-2*pad)):centre.y
    draft.corner=false
    drawEditor()
    report()
  }
  // Launch at startup / Apply cursor at startup: the app owns these, so the switches show what it reports.
  function showStartup(s){
    const launch=byId('cursorStartup'),apply=byId('cursorStartupApply'),hint=byId('cursorStartupHint')
    launch.checked=s.launch
    apply.checked=s.apply
    apply.disabled=!s.keptOnce
    reveal(byId('cursorStartupApplyRow'),s.launch)
    byId('cursorStartupRandom').checked=s.random
    byId('cursorStartupRandom').disabled=!s.canRandom
    reveal(byId('cursorStartupRandomRow'),s.launch&&s.apply)
    const note=s.error||(!s.launch?'':!s.keptOnce?'Keep a cursor once to apply it at startup.':
      !s.apply?'Applying puts your kept cursor on as soon as you sign in, without the Keep countdown.':
      s.random?'Picks one of the saved cursors you have kept before each time you sign in.':
      s.canRandom?'Puts your kept cursor on as soon as you sign in, without the Keep countdown.':
      'Puts your kept cursor on as soon as you sign in. To pick a random one, save a cursor you have kept.')
    hint.hidden=!note
    say(hint,note)
    hint.classList.toggle('error',!!s.error)
  }
  byId('cursorStartup').onchange=e=>send('startup',{launch:e.target.checked})
  byId('cursorStartupApply').onchange=e=>send('startup',{apply:e.target.checked})
  byId('cursorStartupRandom').onchange=e=>send('startup',{random:e.target.checked})
  byId('cursorReset').onclick=()=>send('reset')
  byId('cursorApply').onclick=()=>send('close')
  byId('cursorClose').onclick=()=>send('close')
  test.onclick=()=>{error.hidden=true;send('test')}
  keep.onclick=()=>send('keep')
  restore.onclick=()=>send('restore')

  // ------------------------------------------------------------ Customise menu
  // Three screens: main, Customise and app Settings. Back (and Esc) returns to the one Settings was opened from.
  // Screens: main and Customise, plus Saved cursors and app Settings, which open from the title bar over
  // either of those; Back (and Esc) returns to the screen they were opened from.
  let view='main',returnTo='main'
  const onTop=v=>v==='settings'||v==='saved'
  const order=['main','custom','saved','settings']  // a later screen comes in from the right, an earlier one from the left
  function show(next){
    if(onTop(next)&&!onTop(view))returnTo=view
    if(next==='settings'&&view!=='settings')pointersChanged=false
    const x=12*Math.sign(order.indexOf(next)-order.indexOf(view))
    view=next
    byId('cursorTop').hidden=byId('cursorMain').hidden=view!=='main'
    byId('cursorCustom').hidden=view!=='custom'
    byId('cursorSavedView').hidden=view!=='saved'
    byId('cursorSettings').hidden=view!=='settings'
    reveal(document.querySelector('.cursorStage'),view!=='settings',0,0)  // it stays where it is between the others
    reveal(byId('cursorBack'),view!=='main',4,0)
    say(byId('cursorHeading'),{main:'wave cursor',custom:'Customise',saved:'Saved cursors',settings:'Settings'}[view],x,0)
    if(x)for(const part of {main:['cursorTop','cursorMain'],custom:['cursorCustom'],saved:['cursorSavedView'],settings:['cursorSettings']}[view])enter(byId(part),x)
    byId('cursorGear').setAttribute('aria-pressed',view==='settings')
    byId('cursorSavedButton').setAttribute('aria-pressed',view==='saved')
    byId('cursorCustomise').setAttribute('aria-pressed',view==='custom')
    syncActions()
    ;({custom:document.querySelector('[role=tab][aria-selected=true]'),saved:byId('cursorSavedSearch'),settings:byId('cursorPointers')}[view]||byId('cursorCustomise')).focus()
    scrollTo(0,0)  // the page scrolls when the screen is too short for it
  }
  function back(){show(onTop(view)?returnTo:'main')}
  byId('cursorCustomise').onclick=()=>view==='custom'?show('main'):show('custom')
  byId('cursorBack').onclick=back
  byId('cursorGear').onclick=()=>view==='settings'?back():show('settings')
  byId('cursorSavedButton').onclick=()=>view==='saved'?back():show('saved')
  const tabs=[...document.querySelectorAll('[role=tab]')]
  function showTab(tab){
    const from=tabs.findIndex(t=>t.getAttribute('aria-selected')==='true'),to=tabs.indexOf(tab)
    tab.parentElement.style.setProperty('--tab',to)
    for(const t of tabs){
      const on=t===tab
      t.setAttribute('aria-selected',on)
      t.tabIndex=on?0:-1
      document.querySelector('[data-pane="'+t.dataset.tab+'"]').hidden=!on
    }
    if(to!==from)enter(document.querySelector('[data-pane="'+tab.dataset.tab+'"]'),12*Math.sign(to-from))
  }
  tabs.forEach((t,i)=>{
    t.onclick=()=>showTab(t)
    t.onkeydown=e=>{
      const step=e.key==='ArrowRight'?1:e.key==='ArrowLeft'?-1:0
      if(!step)return
      const next=tabs[(i+step+tabs.length)%tabs.length]
      showTab(next)
      next.focus()
    }
  })
  showTab(tabs[0])

  // Saved cursors
  const deleteButton=byId('cursorDelete')
  let deleteArmed=0
  function armDelete(on){
    clearTimeout(deleteArmed)
    deleteArmed=on?setTimeout(()=>armDelete(false),3000):0
    deleteButton.textContent=on?'Delete?':'Delete'
    deleteButton.classList.toggle('pink',on)
  }
  const sendSaved=type=>{if(saved.index>=0)send(type,{index:saved.index,list:saved.list})}
  byId('cursorLoad').onclick=()=>sendSaved('load')
  deleteButton.onclick=()=>{
    if(!deleteArmed)return armDelete(true)
    armDelete(false)
    sendSaved('delete')
  }
  byId('cursorExportFile').onclick=()=>sendSaved('export')
  byId('cursorImportFile').onclick=()=>send('import')
  const saveName=byId('cursorSaveName')
  function save(){
    send('save',{name:saveName.value})
    saveName.value=''
  }
  byId('cursorSave').onclick=save
  saveName.onkeydown=e=>{
    if(e.key==='Enter')save()
    if(e.key==='Escape'){saveName.blur();e.stopPropagation()}
  }

  // Shortcuts: each field records the next Ctrl/Alt combination pressed in it and reports it as its own message.
  function recordHotkey(id,type){
    const field=byId(id)
    field.onkeydown=e=>{
      e.preventDefault()
      e.stopPropagation()
      if(e.key==='Escape'||e.key==='Tab')return field.blur()
      if(e.key==='Backspace'||e.key==='Delete')return send(type,{modifiers:0,key:0})
      if(['Control','Alt','Shift','Meta'].includes(e.key))return
      const key=e.keyCode
      const ok=(key>=65&&key<=90)||(key>=48&&key<=57)||(key>=112&&key<=135)
      if(!ok)return
      send(type,{modifiers:(e.altKey?1:0)|(e.ctrlKey?2:0)|(e.shiftKey?4:0),key})
    }
    field.onfocus=()=>{field.placeholder='Press keys…'}
    field.onblur=()=>{field.placeholder='Click, then press keys'}
    byId(id+'Clear').onclick=()=>send(type,{modifiers:0,key:0})
  }
  recordHotkey('cursorHotkey','hotkey')
  recordHotkey('cursorNextHotkey','nextHotkey')
  // Updates: the app checks, downloads and installs; the page shows what it reports.
  function showUpdate(m){
    byId('cursorUpdates').checked=m.on
    byId('cursorChannel').value=m.nightly?'nightly':'stable'
    say(byId('cursorChannelHint'),m.nightly?
      'Every change as soon as it passes its tests. Newest features, but may have bugs. Switch back to Stable any time; the next release then installs over it.':
      'Tested, numbered releases only.')

    const status=byId('cursorUpdateStatus')
    say(status,m.status||(m.on?'':'Off: the app never goes online.'))
    status.classList.toggle('available',!!m.available&&!m.busy)
    byId('cursorUpdateCheck').disabled=m.busy
    const install=byId('cursorUpdateInstall')
    reveal(install,!!m.available,0,4)
    install.disabled=m.busy
    install.textContent=m.available?'Update to '+m.available:'Update'
  }
  byId('cursorUpdates').onchange=e=>send('updates',{on:e.target.checked})
  byId('cursorChannel').onchange=e=>send('channel',{nightly:e.target.value==='nightly'})
  byId('cursorUpdateCheck').onclick=()=>send('checkUpdate')
  byId('cursorUpdateInstall').onclick=()=>send('installUpdate')

  // ------------------------------------------------------------ tour
  // Shown once on a first run (the app says so) and from App settings. Each step frames its part of the main screen.
  // Everything else is inert meanwhile; with use, the framed part still works, so it can be tried.
  const steps=[
    {at:['#cursorTop'],use:true,title:'Pick a cursor',
      text:'Click one of your installed osu! skins, or use Choose cursor for an .osk or .png file. You can also drop a file on this window.'},
    {at:['.cursorStage'],use:true,title:'Try it out',
      text:'Move your mouse over the box on the right to try the cursor. The pink dot on the left is the click point, the exact spot that clicks: click the image to move it.'},
    {at:['#cursorMain'],use:true,title:'Make it fit',
      text:'Set the size, put the click point in the centre or the top left corner, and turn on a trail if you like.'},
    {at:['.cursorActions .cursorRow'],title:'Apply, then Keep',
      text:'Apply puts the cursor on everywhere in Windows. Click Keep within 15 seconds, or your old pointer comes back by itself. Revert brings it back any time.'},
    {at:['#cursorCustomise','#cursorSavedButton','#cursorGear'],title:'More to explore',
      text:'The palette opens Customise, with colours, trails and click effects. The floppy disk opens Saved cursors. The gear opens App settings, with startup, shortcuts and updates.'},
    {at:['#cursorApply'],title:'It stays in the tray',
      text:'Done closes this window, but wave cursor keeps running next to the clock. Click its icon to open this window again, or right-click it to turn the cursor off or quit.'},
  ]
  const tourCard=byId('cursorTour'),tourFrame=byId('cursorTourFrame')
  let tourStep=-1,tourFrom=null,tourMove=null
  // Where an element is laid out in the window, whatever animation is moving it now.
  function placeOf(el){
    let left=0,top=0
    for(let e=el;e&&e!==editor;e=e.offsetParent){left+=e.offsetLeft;top+=e.offsetTop}
    return {left,top,right:left+el.offsetWidth,bottom:top+el.offsetHeight}
  }
  // The frame glides by CSS. The card is put in place at once, then slides there from where it was seen.
  function placeTour(first,scroll){
    if(tourStep<0)return
    const boxes=steps[tourStep].at.map(s=>placeOf(document.querySelector(s)))
    const pad=8,left=Math.min(...boxes.map(b=>b.left))-pad,right=Math.max(...boxes.map(b=>b.right))+pad
    const top=Math.min(...boxes.map(b=>b.top))-pad,bottom=Math.max(...boxes.map(b=>b.bottom))+pad
    tourFrame.style.cssText='left:'+left+'px;top:'+top+'px;width:'+(right-left)+'px;height:'+(bottom-top)+'px'
    // Under the frame if there is room, else over it.
    const height=tourCard.offsetHeight,under=bottom+12
    const seen=()=>tourCard.getBoundingClientRect().top-editor.getBoundingClientRect().top
    const was=seen()
    if(tourMove)tourMove.cancel()
    tourCard.style.top=Math.max(8,under+height<=editor.offsetHeight-8?under:top-12-height)+'px'
    if(scroll)tourCard.scrollIntoView({block:'nearest'})
    const by=was-seen(),duration=motion('--slow')
    if(!first&&Math.abs(by)>=1&&duration>1)
      tourMove=tourCard.animate({transform:['translateY('+by+'px)','none']},{duration,easing:getComputedStyle(root).getPropertyValue('--ease').trim()})
  }
  function showTour(next){
    const step=steps[next],first=tourCard.hidden,x=first?0:12*Math.sign(next-tourStep)
    tourStep=step?next:-1
    const framed=step?step.at.map(s=>document.querySelector(s)):[]
    tourCard.hidden=tourFrame.hidden=!step
    for(const el of editor.children)el.inert=el===tourCard?!step:!!step&&el!==ghost&&el.id!=='cursorClose'&&!(step.use&&framed.includes(el))
    if(!step){
      if(tourFrom&&tourFrom.isConnected&&tourFrom.offsetHeight)tourFrom.focus()
      return
    }
    say(byId('cursorTourTitle'),step.title,x,0)
    say(byId('cursorTourText'),step.text,x,0)
    byId('cursorTourCount').textContent=(next+1)+' of '+steps.length
    reveal(byId('cursorTourBack'),!!next,0,0)
    reveal(byId('cursorTourSkip'),next<steps.length-1,0,0)
    byId('cursorTourNext').textContent=next===steps.length-1?'Got it':'Next'
    byId('cursorTourNext').focus({preventScroll:true})
    placeTour(first,true)
  }
  function startTour(){
    show('main')
    tourFrom=byId('cursorCustomise')
    showTour(0)
    send('tourShown')
  }
  byId('cursorTourStart').onclick=startTour
  byId('cursorTourNext').onclick=()=>showTour(tourStep+1)
  byId('cursorTourBack').onclick=()=>showTour(tourStep-1)
  byId('cursorTourSkip').onclick=()=>showTour(steps.length)

  // A frameless window: drag it by any empty part of the panel; Esc goes back, or closes it like the dialog.
  editor.addEventListener('mousedown',e=>{
    if(e.button===0&&!e.target.closest('button,select,input,label,#cursorTry,.gallery,#cursorTour,output,p,b,h3'))send('drag')
  })
  document.addEventListener('keydown',e=>{
    if(e.key!=='Escape')return
    if(!tourCard.hidden)showTour(steps.length)
    else if(view!=='main')back()
    else send('close')
  })
  document.addEventListener('contextmenu',e=>e.preventDefault())
  new ResizeObserver(()=>{
    placeTour()
    send('height',{h:Math.ceil(editor.getBoundingClientRect().height)})
  }).observe(editor)

  update('off')
  send('ready')
})()
