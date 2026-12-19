// Cursor editor from osu!wave src/cursor.js, src/icons.js and src/surface.js,
// Copyright (c) 2026 tohrumeow, MIT License. The player bridge is replaced by WebView2 messages:
// the app owns skins, settings and the Windows session; this page draws and reports changes.
(()=>{
  const root=document.documentElement
  const byId=id=>document.getElementById(id)
  const host=window.chrome&&window.chrome.webview
  const send=(type,data)=>{if(host)host.postMessage(Object.assign({type},data||{}))}
  const clamp=n=>Math.min(1,Math.max(0,n))

  // src/icons.js
  const shapes={close:'M6 6L18 18M6 18L18 6',folder:'M2 6Q2 4 4 4H9L12 7H20Q22 7 22 9V18Q22 20 20 20H4Q2 20 2 18ZM3 10H21'}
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
  // Rotates the hue of straight-alpha RGBA pixels, keeping HSL saturation and lightness.
  // Same maths as CursorRenderer.ShiftHue in the app, so the preview matches Windows.
  function rotate(r,g,b,deg){
    r/=255;g/=255;b/=255
    const max=Math.max(r,g,b),min=Math.min(r,g,b),l=(max+min)/2,c=max-min
    if(!c)return null
    let h=max===r?(g-b)/c%6:max===g?(b-r)/c+2:(r-g)/c+4
    h=((h*60+deg)%360+360)%360
    const x=c*(1-Math.abs(h/60%2-1)),m=l-c/2
    const [r1,g1,b1]=h<60?[c,x,0]:h<120?[x,c,0]:h<180?[0,c,x]:h<240?[0,x,c]:h<300?[x,0,c]:[c,0,x]
    const byte=v=>Math.max(0,Math.min(255,Math.round(v*255)))
    return [byte(r1+m),byte(g1+m),byte(b1+m)]
  }
  function shiftHue(data,deg){
    if(!(deg%360))return
    for(let i=0;i<data.length;i+=4){
      if(!data[i+3])continue
      const rgb=rotate(data[i],data[i+1],data[i+2],deg)
      if(rgb){data[i]=rgb[0];data[i+1]=rgb[1];data[i+2]=rgb[2]}
    }
  }
  const dotColor=deg=>{const rgb=rotate(255,128,171,deg);return 'rgb('+rgb.join(',')+')'}
  function render(img,size,middle,hue){
    const canvas=document.createElement('canvas')
    canvas.width=canvas.height=size
    const ctx=canvas.getContext('2d')
    const ratio=size/Math.max(img.naturalWidth,img.naturalHeight)
    function draw(bitmap,scale){
      const w=bitmap.naturalWidth*scale,h=bitmap.naturalHeight*scale
      ctx.drawImage(bitmap,(size-w)/2,(size-h)/2,w,h)
    }
    draw(img,ratio)
    if(middle)draw(middle.img,ratio*middle.ratio)
    const image=ctx.getImageData(0,0,size,size),pixels=image.data
    let visible=0
    for(let i=3;i<pixels.length;i+=4)if(pixels[i]>40)visible++
    if(visible<3)throw Error('Invisible cursor')
    if(hue){shiftHue(pixels,hue);ctx.putImageData(image,0,0)}
    return canvas.toDataURL()
  }
  const builtin=load('assets/cursor.svg')

  // The trail and press feedback, for the preview area only.
  const path=[]
  let mark,canvas,trailState,texture,frame=0,press,pressed,release,pressState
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
    mark=canvas=trailState=null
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
    const k=1/devicePixelRatio
    ghost.style.width=ghost.style.height=draft.size*k+'px'
    place(ghost,e.clientX-Math.round((draft.size-1)*draft.x)*k,e.clientY-Math.round((draft.size-1)*draft.y)*k)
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
    const head=path.at(-1),size=trailState.size
    const textured=texture&&texture.complete&&texture.naturalWidth
    const width=size*(textured ? .65:.21)*trailState.trailWidth/100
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
    ctx.fillStyle=dotColor(trailState.hue||0)
    let previous=path[0]
    for(const p of path){
      const dx=p.x-previous.x,dy=p.y-previous.y
      const steps=Math.max(1,Math.ceil(Math.hypot(dx,dy)/Math.max(1,width*.12)))
      for(let j=1;j<=steps;j++){
        const f=j/steps
        const age=now-previous.at-(p.at-previous.at)*f
        const strength=clamp(1-age/life)
        const d=width*(.32+.68*strength)
        const x=previous.x+dx*f-left,y=previous.y+dy*f-top
        ctx.globalAlpha=strength*strength*(textured ? .53:.4)
        if(textured)ctx.drawImage(texture,x-d/2,y-d/2,d,d)
        else{
          ctx.beginPath()
          ctx.arc(x,y,d/2,0,2*Math.PI)
          ctx.fill()
        }
      }
      previous=p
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
      if(state.tail){
        texture=new Image()
        texture.src=state.tail
        if(state.hue)texture.decode().then(()=>{
          if(trailState!==state)return
          const shifted=new Image()
          shifted.src=render(texture,64,null,state.hue)
          texture=shifted
        }).catch(()=>{})
      }
    }
    const samples=e.getCoalescedEvents&&e.getCoalescedEvents()
    const now=performance.now()
    for(const sample of samples&&samples.length?samples:[e]){
      const p={x:sample.clientX,y:sample.clientY,at:now+sample.timeStamp-e.timeStamp}
      if(p.x<0||p.y<0||p.x>=innerWidth||p.y>=innerHeight)continue
      // Collapse excess input samples without losing the start of each curve.
      if(path.length>1&&p.at-path.at(-2).at<3)path[path.length-1]=p
      else path.push(p)
    }
    if(path.length>128)path.splice(0,path.length-128)
    if(!frame)frame=requestAnimationFrame(drawTrail)
  }
  function expand(e,state,layer){
    clearPress()
    const img=state.preview
    const k=1/devicePixelRatio
    const size=img?state.size:26
    const hotspot=n=>Math.round((size-1)*(img?n:.5))*k
    const x=hotspot(state.x),y=hotspot(state.y)
    press=overlay('wavePress',layer)
    pressState=state
    const face=document.createElement('i')
    face.style.cssText='width:'+size*k+'px;height:'+size*k+'px;left:-'+x+'px;top:-'+y+'px;transform-origin:'+x+'px '+y+'px'
    if(img)face.style.backgroundImage='url("'+img+'")'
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
    if(e.type==='pointerdown')expand(e,state,layer)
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

  const editor=byId('cursorEditor')
  editor.append(ghost)
  const skins=byId('cursorSkins')
  const point=byId('cursorPoint'),target=point.querySelector('i')
  const error=byId('cursorError'),open=byId('cursorImport')
  const test=byId('cursorTest'),keep=byId('cursorKeep'),restore=byId('cursorRestore')
  let draft,bitmap,revision=0,status='off'

  function report(){
    send('change',{size:draft.size,x:draft.x,y:draft.y,corner:draft.corner,trail:draft.trail,trailLength:draft.trailLength,trailWidth:draft.trailWidth,allPointers:!!draft.allPointers,hue:draft.hue||0})
  }
  function draw(){
    byId('cursorName').textContent=draft.name
    byId('cursorSize').value=draft.size
    byId('cursorSize').style.setProperty('--progress',(draft.size-16)/112*100+'%')
    byId('cursorTrail').checked=draft.trail
    for(const [id,value,text,min,max] of [['cursorTrailLength',draft.trailLength,draft.trailLength+' ms',50,600],
                                          ['cursorTrailWidth',draft.trailWidth,draft.trailWidth+'%',25,300],
                                          ['cursorHue',draft.hue||0,(draft.hue>0?'+':'')+(draft.hue||0)+'°',-180,180]]){
      byId(id).value=value
      byId(id).style.setProperty('--progress',(value-min)/(max-min)*100+'%')
      byId(id+'Value').textContent=text
    }
    document.querySelectorAll('.trailOption').forEach(el=>el.hidden=!draft.trail)
    byId('cursorAll').checked=!!draft.allPointers
    byId('cursorValue').textContent=Number((draft.size/64).toFixed(2))+'× · '+draft.size+' px'
    byId('cursorAnchor').value=draft.corner?'corner':draft.x===.5&&draft.y===.5?'center':'manual'
    point.querySelector('img').src=render(bitmap,96,null,draft.hue)
    target.style.left=draft.x*100+'%'
    target.style.top=draft.y*100+'%'
    draft.preview=render(bitmap,draft.size,null,draft.hue)
    ghost.src=draft.preview
    if(lastTry)showGhost(lastTry)
  }
  async function change(state){
    const id=++revision
    const img=await (state.image?load(state.image):builtin)
    if(id!==revision)return
    // Validate the final image even at the smallest selectable size.
    render(img,16)
    draft=state
    bitmap=img
    error.hidden=true
    clearTrail()
    draw()
  }
  function showError(text){
    error.textContent=text
    error.hidden=false
  }
  // Apply starts the 15 second check; Keep (with a countdown) confirms it; Revert puts Windows' pointers back.
  let countdown=0
  function update(next,text){
    status=next
    const running=status==='trial'||status==='active'||status==='spawning'
    test.hidden=status==='trial'
    keep.hidden=status!=='trial'
    test.textContent=status==='active'?'Applied':status==='spawning'?'Applying…':'Apply'
    test.disabled=running
    restore.disabled=!running||status==='spawning'
    clearInterval(countdown)
    if(status==='trial'){
      const end=Date.now()+15000
      const tick=()=>{keep.textContent='Keep · '+Math.max(0,Math.ceil((end-Date.now())/1000))}
      tick()
      countdown=setInterval(tick,250)
      keep.focus()
    }
    const state=byId('cursorState')
    state.textContent=status==='trial'?'Click Keep, or Windows goes back to your previous cursor when the countdown ends.':
      status==='error'?(text||'Pointer error. Check the pointer scheme in Windows mouse settings.'):''
    state.classList.toggle('error',status==='error')
    state.hidden=!state.textContent
  }
  function listSkins(names){
    skins.length=1
    names.forEach((name,index)=>skins.add(new Option(name,String(index))))
    skins.add(new Option('Add osu! folder…','folder'))
    skins.value=''
  }

  if(host)host.addEventListener('message',e=>{
    const m=e.data
    if(m.type==='draft')change(m.draft).catch(()=>showError('Could not load cursor. Choose a skin with cursor.png or a visible PNG up to 1024 × 1024 and 2 MB.'))
    else if(m.type==='skins')listSkins(m.skins)
    else if(m.type==='status')update(m.state,m.text)
    else if(m.type==='error')showError(m.text)
    else if(m.type==='trail'&&draft){draft.trail=m.on;clearTrail();draw()}
    else if(m.type==='startup')showStartup(m)
    else if(m.type==='lazer'&&m.on)byId('cursorIntro').textContent+=' For osu!lazer skins, export the skin from lazer (Settings → Skin → Export) and open the .osk.'
  })

  open.onclick=()=>send('open')
  skins.onchange=()=>{
    const value=skins.value
    skins.value=''
    if(value==='folder')send('folder')
    else if(value!=='')send('pick',{index:Number(value)})
  }
  byId('cursorSize').oninput=e=>{draft.size=e.target.valueAsNumber;draw();report()}
  byId('cursorTrail').onchange=e=>{draft.trail=e.target.checked;clearTrail();draw();report()}
  byId('cursorTrailLength').oninput=e=>{draft.trailLength=e.target.valueAsNumber;draw();report()}
  byId('cursorHue').oninput=e=>{draft.hue=e.target.valueAsNumber;clearTrail();draw();report()}
  // Double-click the hue slider to go back to the skin's own colours.
  byId('cursorHue').ondblclick=()=>{draft.hue=0;clearTrail();draw();report()}
  byId('cursorTrailWidth').oninput=e=>{draft.trailWidth=e.target.valueAsNumber;clearTrail();draw();report()}
  byId('cursorAnchor').onchange=e=>{
    draft.corner=e.target.value==='corner'
    draft.x=draft.y=draft.corner?0:.5
    if(draft.corner&&!draft.image){draft.x=2/28;draft.y=2/30}
    draw()
    report()
  }
  point.onclick=e=>{
    const box=point.getBoundingClientRect()
    draft.x=e.detail?clamp((e.clientX-box.left)/box.width):.5
    draft.y=e.detail?clamp((e.clientY-box.top)/box.height):.5
    draft.corner=false
    draw()
    report()
  }
  byId('cursorAll').onchange=e=>{draft.allPointers=e.target.checked;report()}
  // Launch at startup / Apply cursor at startup: the app owns these, so the switches show what it reports.
  function showStartup(s){
    const launch=byId('cursorStartup'),apply=byId('cursorStartupApply'),hint=byId('cursorStartupHint')
    launch.checked=s.launch
    apply.checked=s.apply
    apply.disabled=!s.keptOnce
    byId('cursorStartupApplyRow').hidden=!s.launch
    hint.textContent=s.error||(!s.launch?'':s.keptOnce?'Puts your kept cursor on as soon as you sign in, without the Keep countdown.':'Keep a cursor once to apply it at startup.')
    hint.classList.toggle('error',!!s.error)
    hint.hidden=!hint.textContent
  }
  byId('cursorStartup').onchange=e=>send('startup',{launch:e.target.checked})
  byId('cursorStartupApply').onchange=e=>send('startup',{apply:e.target.checked})
  byId('cursorReset').onclick=()=>send('reset')
  byId('cursorApply').onclick=()=>send('close')
  byId('cursorClose').onclick=()=>send('close')
  test.onclick=()=>{error.hidden=true;send('test')}
  keep.onclick=()=>send('keep')
  restore.onclick=()=>send('restore')

  // A frameless window: drag it by any empty part of the panel; Esc closes it like the dialog.
  editor.addEventListener('mousedown',e=>{
    if(e.button===0&&!e.target.closest('button,select,input,label,#cursorTry,output,p,b'))send('drag')
  })
  document.addEventListener('keydown',e=>{if(e.key==='Escape')send('close')})
  document.addEventListener('contextmenu',e=>e.preventDefault())
  new ResizeObserver(()=>send('height',{h:Math.ceil(editor.getBoundingClientRect().height)})).observe(editor)

  update('off')
  send('ready')
})()
