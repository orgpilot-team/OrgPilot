// Each export has its own paint servers and animation names.
function mark(index, id, mode = 'static', light = false) {
  const live = mode === 'motion'
  const tiny = mode === 'icon'
  const paint = key => 'url(#' + id + key + ')'
  const gradient = (key, colors, diagonal = false) =>
    `<linearGradient id="${id+key}" x1="0" x2="${diagonal ? 1 : 0}" y1="0" y2="1">${colors.map((color,i)=>`<stop offset="${i/(colors.length-1)}" stop-color="${color}"/>`).join('')}</linearGradient>`
  const blue = light && !tiny ? ['#5869ff','#204fff','#1934ad'] : ['#92aaff','#5869ff','#204fff']
  const aqua = light && !tiny ? ['#22d3ee','#009ac3','#0e7490'] : ['#bcfaff','#22d3ee','#268aff']
  const defs = gradient('b',blue,true)+gradient('a',aqua,true)+gradient('f',['#182fae','#5869ff','#99bcff'],true)
  const path = (d,fill,extra='')=>`<path d="${d}" fill="${paint(fill)}" ${extra}/>`
  const motion = (name,delay=0)=>live ? `class="${id+name}" style="animation-delay:${delay}s"` : ''
  let styles='', body=''
  function animate(name,seconds,frames) {
    styles+=`@keyframes ${id+name}{${frames}} .${id+name}{transform-origin:48px 48px;animation:${id+name} ${seconds}s ease-in-out infinite}`
  }
  // The blue dal and its lower fold retain the original geometry.
  const bowl='M46 5C61 16 84 39 88 56C93 78 76 89 53 89H9L23 68H54C69 68 74 64 67 54C59 43 46 32 33 24Z'
  body=path(bowl,'b')
  if(!tiny) body+=path('M9 89L23 68H54C68 68 74 64 67 54C84 72 66 86 43 89Z','f')
  if(index===0){
    body+=path('M5 60L21 36Q24 31 29 34L56 54Q61 59 52 60Z','a',motion('lift'))
    if(live){
      body+=`<clipPath id="${id}cut"><path d="${bowl}"/></clipPath><g clip-path="${paint('cut')}"><path d="M-21 -10H-4L-45 110H-62Z" fill="#dcffff" ${motion('light')}/></g>`
      animate('light',8,'0%,12%{transform:translateX(0);opacity:0}30%{opacity:.34}58%,100%{transform:translateX(155px);opacity:0}')
      animate('lift',8,'0%,15%,68%,100%{transform:none}39%{transform:translate(2px,-2px)}')
    }
  } else {
    // The light follows the centre of each cut. The base stays fully visible.
    const routes=[
      null,
      {
        shape:tiny?'M2 59C10 39 40 48 22 26C60 45 30 49 25 59Z':
          'M3 60C14 40 51 49 23 28C66 47 33 49 26 60Z',
        line:'M12 61C20 46 56 48 23 28', width:8, duration:8
      },
      {
        shape:tiny?'M2 59L12 44H27L35 32L47 42L35 59Z':
          'M4 60L13 46H28L36 34L47 43L36 60Z',
        fold:tiny?'':'M28 46L36 60L47 43L36 34Z',
        line:'M3 53H28Q33 53 35 49L43 37', width:10, duration:7
      },
      {
        shape:tiny?'M1 59L23 26L34 35Q17 41 14 59ZM25 59Q27 46 42 42L59 59Z':
          'M3 60L24 29L34 36C21 40 17 51 18 60ZM29 60C28 49 33 42 40 41L55 54Q61 60 53 60Z',
        line:'M24 64C21 49 28 39 40 37', width:18, duration:9
      },
      {
        shape:tiny?'M2 59L12 46H33L24 37L33 27L52 45Q64 59 45 59Z':
          'M3 60L11 48H36L26 40A7 7 0 1 1 35 30L53 46Q66 60 47 60ZM27 35A3.5 3.5 0 1 0 34 35A3.5 3.5 0 1 0 27 35Z',
        line:'M3 54H44Q54 54 46 47L31 35', width:8, duration:8.5
      }
    ]
    const route=routes[index]
    body+=path(route.shape,'a','fill-rule="evenodd"')
    if(route.fold) body+=path(route.fold,'f')
    if(live){
      body+=`<clipPath id="${id}cut"><path d="${route.shape}" clip-rule="evenodd"/></clipPath>
        <g clip-path="${paint('cut')}"><path d="${route.line}" pathLength="100" fill="none" stroke="#edffff" stroke-width="${route.width}" stroke-linecap="round" stroke-dasharray="27 140" opacity="0" ${motion('guide')}/></g>`
      animate('guide',route.duration,'0%,8%{stroke-dashoffset:34;opacity:0}24%{opacity:.38}48%{opacity:.56}70%,100%{stroke-dashoffset:-114;opacity:0}')
    }
  }
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="${tiny?'1 1 94 94':'0 0 96 96'}" width="96" height="96" role="img" aria-label="دیدراه"><defs>${defs}</defs>${live?`<style>${styles}@media(prefers-reduced-motion:reduce){#${id}art *{animation:none!important}}</style>`:''}<g id="${id}art">${body}</g></svg>`
}
