import { use } from 'echarts/core'
import { PieChart } from 'echarts/charts'
import type { BarSeriesOption, LineSeriesOption, PieSeriesOption } from 'echarts/charts'
import type { ChartSpec, ChartUnavailable } from '../../api/account-contract'
import { ChartHost } from './ChartHost'
import { SalesTrendPlot } from './SalesTrendChart'
import type { ChartOption } from './echarts-runtime'
import './product-charts.css'

use([PieChart])
const number = (value:string|null) => value===null ? null : Number(value)

function ProductChart({chart}:{chart:ChartSpec}) {
  const series: (BarSeriesOption|LineSeriesOption|PieSeriesOption)[]=chart.type==='donut' ?
    [{type:'pie',radius:['42%','70%'],data:chart.categories.map((cat,i)=>({name:cat.labelFa,value:Number(chart.series[0].points[i].value!)}))}]
    : chart.series.map((s):BarSeriesOption|LineSeriesOption=>{
      const common={name:s.labelFa,data:s.points.map(p=>number(p.value)),
        ...(chart.targetLine?{markLine:{symbol:'none' as const,data:[{name:chart.targetLine.labelFa,yAxis:Number(chart.targetLine.value)}]}}:{})}
      return chart.type==='line'?{...common,type:'line',connectNulls:false}:{...common,type:'bar',stack:chart.type==='stacked_bar'?'total':undefined}
    })
  const option:ChartOption={
    animation:false,tooltip:{trigger:chart.type==='donut'?'item':'axis',renderMode:'richText',confine:true},
    legend:{show:chart.series.length>1||chart.type==='donut'},
    ...(chart.type==='donut'?{}:{grid:{left:12,right:16,top:36,bottom:22,outerBoundsMode:'same' as const},
      xAxis:{type:'category' as const,data:chart.categories.map(c=>c.labelFa),axisLabel:{hideOverlap:true}},
      yAxis:{type:'value' as const,name:chart.unit}}),series,
  }
  return <section className="didrah-assistant-analysis-chart didrah-product-chart" aria-label={chart.titleFa}>
    <h3>{chart.titleFa}</h3>
    <ChartHost name={chart.titleFa} option={option}/>
    <details className="didrah-product-chart-evidence didrah-scrollbar"><summary>داده‌ها و شواهد نمودار</summary>
      <table><caption>{chart.titleFa} · {chart.unit}</caption>
        <thead><tr><th scope="col">دسته</th>{chart.series.map(s=><th scope="col" key={s.id}>{s.labelFa}</th>)}</tr></thead>
        <tbody>{chart.categories.map((c,i)=><tr key={c.id}><th scope="row">{c.labelFa}</th>
          {chart.series.map(s=><td key={s.id}><bdi>{s.points[i].value??'ثبت نشده'}</bdi>
            <small> · <bdi>{s.points[i].lineage.queryId}</bdi></small></td>)}</tr>)}</tbody>
      </table>
      <p>نسخهٔ داده: <bdi>{chart.snapshotId}</bdi></p>
    </details>
  </section>
}

type LuminousArea = { formatCategory: (category: ChartSpec['categories'][number]) => string; seriesLabel: string }

export function ProductCharts({ charts, unavailable, luminousArea }: {
  charts: readonly ChartSpec[]; unavailable: readonly ChartUnavailable[]; luminousArea?: LuminousArea
}) {
  return <>{charts.map(chart => {
    if (!luminousArea) return <ProductChart key={chart.chartId} chart={chart} />
    if (chart.type !== 'line' || chart.series.length !== 1) return null
    const data = chart.categories.map((category, index) => ({
      id: category.id, day: luminousArea.formatCategory(category), current: chart.series[0].points[index].value, previous: null,
    }))
    return <SalesTrendPlot key={chart.chartId} data={data} unit={chart.unit} accessibleName={chart.titleFa}
      currentLabel={luminousArea.seriesLabel} previousLabel={null} compact />
  })}
    {unavailable.map(chart=><p role="status" key={chart.chartId}>{chart.messageFa}</p>)}</>
}
