const concepts = [
  ['نسخهٔ اول','Original',8,'مثلث فیروزه‌ای و حرکت نور روی قوس «د» را برای مقایسه با چهار مسیر تازه حفظ کرده‌ایم.'],
  ['پیچ راه','The Bend',8,'راه از دهانهٔ باز «د» آغاز می‌شود. در امتداد قوس حرف می‌پیچد و در دوردست باریک می‌شود. نور از بخش پهن مسیر به انتهای باریک آن می‌رسد.'],
  ['تغییر مسیر','The Turn',7,'یک نوار از سمت چپ وارد «د» می‌شود. نوار در نقطهٔ تصمیم تا می‌خورد و رو به بالا می‌رود. نور از روی خط تا عبور می‌کند و جهت تازه را نشان می‌دهد.'],
  ['گذرگاه','The Passage',9,'فاصلهٔ میان دو سطح فیروزه‌ای یک گذرگاه می‌سازد. نور لبه‌های گذرگاه را روشن می‌کند تا مسیر میان دو سطح دیده شود.'],
  ['مقصد','Arrival',8.5,'راه از امتداد خط پایهٔ «د» برمی‌گردد و به حلقه‌ای در انتهای مسیر می‌رسد. نور تا همین نقطه پیش می‌رود و آرام محو می‌شود.']
]
const $ = id => document.getElementById(id)
const reduced = matchMedia('(prefers-reduced-motion: reduce)')
let selected = 1, light = false, moving = true, paused = false
const icon = d => `<svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="${d}"/></svg>`
const entries = [
  ['داشبورد','M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z'],
  ['دستیار هوشمند','M4 18V7Q4 4 7 4H17Q21 4 21 8V14Q21 18 17 18H9L4 21ZM8 10h8M8 14h5'],
  ['گزارش‌ها','M4 3h11l5 5v13H4ZM14 3v6h6M8 13h8M8 17h5']
]
function rail(compact, variant) {
  return `<div class="rail ${compact?'mini':''}"><div class="brand">${mark(selected,compact?'small':'wide',variant,light)}${compact?'':'دستیار هوشمند'}</div>${entries.map(([label,d])=>`<div class="row">${icon(d)}${compact?'':label}</div>`).join('')}</div>`
}
function updatePlayback(){
  document.body.classList.toggle('paused',paused || document.hidden)
  $('play').disabled = reduced.matches || !moving
  $('play').innerHTML = reduced.matches ? 'کاهش حرکت فعال است' : !moving ? 'نمای ثابت' :
    paused ? icon('M6 4L19 12L6 20Z')+'پخش' : icon('M8 5V19M16 5V19')+'توقف'
  $('play').setAttribute('aria-label',$('play').textContent)
}
function render(){
  document.body.classList.toggle('light',light)
  $('theme').innerHTML = light ? icon('M20 15A9 9 0 0 1 9 3A9 9 0 1 0 20 15Z')+'حالت تیره' :
    icon('M17 12a5 5 0 1 1-10 0a5 5 0 1 1 10 0M12 2v2M12 20v2M2 12h2M20 12h2M5 5l1 1M18 18l1 1M5 19l1-1M18 6l1-1')+'حالت روشن'
  const [name,english,duration,story]=concepts[selected]
  const mode=moving && !reduced.matches?'motion':'static'
  concepts.forEach(([fa,en],i)=>{
    const button=$('choices').children[i]
    button.innerHTML=mark(i,'pick'+i,'static',light)+`<span>${fa}<small dir="ltr">${en}</small></span><i>0${i}</i>`
    button.setAttribute('aria-pressed',selected===i)
  })
  $('live').disabled=reduced.matches
  $('live').setAttribute('aria-pressed',mode==='motion')
  $('still').setAttribute('aria-pressed',mode==='static')
  $('number').textContent='0'+selected+'   /   '+english.toUpperCase()
  $('art').innerHTML=mark(selected,'main',mode,light)
  $('original').innerHTML=mark(0,'baseline','static',light)+'<span>نسخهٔ اول</span>'
  $('compare').disabled=selected===0
  $('pair').classList.toggle('split',selected!==0 && comparing)
  $('compare').setAttribute('aria-pressed',selected!==0 && comparing)
  $('period').textContent=mode==='motion'?duration+' S  /  LOOP':'STATIC'
  $('title').textContent=name
  $('story').textContent=story
  $('rails').innerHTML=rail(false,mode)+rail(true,mode)
  $('tabs').innerHTML=[16,32].map(n=>`<div class="tab"><div class="tabIcon" style="width:${n}px">${mark(selected,'tab'+n,'icon')}</div>دیدراه<small dir="ltr">${n} px</small></div>`).join('')
  updatePlayback()
}
concepts.forEach((_,i)=>{
  const button=document.createElement('button')
  button.onclick=()=>{selected=i;render()}
  $('choices').append(button)
})
let comparing=false
$('compare').onclick=()=>{comparing=!comparing;render()}
$('theme').onclick=()=>{light=!light;render()}
$('live').onclick=()=>{moving=true;paused=false;render()}
$('still').onclick=()=>{moving=false;render()}
$('play').onclick=()=>{paused=!paused;updatePlayback()}
document.addEventListener('visibilitychange',updatePlayback)
reduced.addEventListener('change',render)
const comparison=[
 ['تمایز','مثلث ساده','قوس در دل قوس','تای دو رنگ','راه در فضای خالی','حلقهٔ پیوسته'],
 ['معنا','جهت نامشخص','عمق و پیشروی','انتخاب جهت','کشف راه','رسیدن به هدف'],
 ['ماندگاری','فرم فشرده','پیچ نرم','شکست تیز','شکاف مرکزی','بازگشت خط'],
 ['۱۶ پیکسل','واضح','سر باریک‌تر','تای ساده‌تر','شکاف بازتر','بدون سوراخ حلقه'],
 ['ترکیب','دو سطح مجزا','هماهنگ با قوس','هندسی و زاویه‌دار','تعادل دو سطح','خط پایهٔ مشترک'],
 ['حرکت','دو لایه','یک رد نور','یک رد نور','نور روی دو لبه','یک رد نور']
]
$('matrix').innerHTML='<table><thead><tr><th>معیار</th>'+concepts.map(([fa])=>'<th>'+fa+'</th>').join('')+'</tr></thead><tbody>'+comparison.map(([key,...cells])=>'<tr><th>'+key+'</th>'+cells.map(c=>'<td>'+c+'</td>').join('')+'</tr>').join('')+'</tbody></table>'
function download(blob,name){
  const a=document.createElement('a')
  a.href=URL.createObjectURL(blob)
  a.download=name
  a.click()
  setTimeout(()=>URL.revokeObjectURL(a.href),30000)
}
async function exportMark(type){
  const size=Number(type)
  const kind=size?'icon':type
  const name='didrah-path-'+['original','bend','turn','passage','arrival'][selected]+'-'+kind
  const svg=mark(selected,'didrah'+selected,kind,light)
  const blob=new Blob([svg],{type:'image/svg+xml'})
  if(!size) return download(blob,name+(kind==='icon'?'':light?'-light':'-dark')+'.svg')
  const canvas=document.createElement('canvas')
  canvas.width=canvas.height=size
  const img=new Image()
  img.src=URL.createObjectURL(blob)
  try {
    await img.decode()
    canvas.getContext('2d').drawImage(img,0,0,size,size)
    canvas.toBlob(png=>download(png,name+'-'+size+'.png'))
  } finally {URL.revokeObjectURL(img.src)}
}
for(const button of $('exports').children) button.onclick=()=>exportMark(button.dataset.file)
render()
