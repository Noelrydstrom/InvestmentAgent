import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  LOCALE_ID,
  OnDestroy,
  afterNextRender,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { Chart, registerables } from 'chart.js';
import { Holding } from '../models/portfolio.models';

Chart.register(...registerables);

// Samma färger som i styles/_variables.scss (canvas kan inte läsa SCSS-variabler)
const COLORS = {
  up: '#3dd6a0',
  down: '#ff7a70',
  text: '#eaf0fa',
  muted: '#97a9c6',
  grid: '#1f2e48',
  card: '#101b2e',
  tooltip: '#0b1426',
  border: '#3b5b8c',
};

@Component({
  selector: 'app-holding-chart',
  templateUrl: './holding-chart.html',
  styleUrl: './holding-chart.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class HoldingChart implements OnDestroy {
  holding = input.required<Holding>();

  // Ordningen matchar datasets i draw()
  series = signal([
    { label: 'Kurs', visible: true, dashed: false },
    { label: 'Inköpspris', visible: true, dashed: true },
  ]);

  private canvas = viewChild.required<ElementRef<HTMLCanvasElement>>('canvas');
  private locale = inject(LOCALE_ID);
  private chart?: Chart;

  constructor() {
    afterNextRender(() => this.draw());
  }

  toggle(index: number): void {
    this.series.update((all) =>
      all.map((s, i) => (i === index ? { ...s, visible: !s.visible } : s)),
    );
    this.chart?.setDatasetVisibility(index, this.series()[index].visible);
    this.chart?.update();
  }

  private draw(): void {
    const h = this.holding();
    const canvas = this.canvas().nativeElement;
    const color = h.currentPrice >= h.avgCostPrice ? COLORS.up : COLORS.down;
    const font = { family: getComputedStyle(canvas).fontFamily, size: 11 };

    this.chart = new Chart(canvas, {
      type: 'line',
      data: {
        labels: h.prices.map((p) => this.formatDate(p.date)),
        datasets: [
          {
            label: 'Kurs',
            data: h.prices.map((p) => p.close),
            borderColor: color,
            backgroundColor: color + '1f',
            pointBackgroundColor: color,
            pointBorderColor: COLORS.card,
            borderWidth: 2,
            pointBorderWidth: 2,
            pointRadius: 4,
            pointHoverRadius: 6,
            fill: true,
            tension: 0.25,
          },
          {
            label: 'Inköpspris',
            data: h.prices.map(() => h.avgCostPrice),
            borderColor: COLORS.muted,
            backgroundColor: COLORS.muted,
            borderWidth: 2,
            borderDash: [6, 6],
            pointRadius: 0,
            pointHoverRadius: 0,
            fill: false,
          },
        ],
      },
      options: {
        responsive: true,
        maintainAspectRatio: false,
        interaction: { mode: 'index', intersect: false },
        scales: {
          x: {
            grid: { display: false },
            border: { color: COLORS.grid },
            ticks: { color: COLORS.muted, font, maxRotation: 0, autoSkipPadding: 12 },
          },
          y: {
            grid: { color: COLORS.grid },
            border: { display: false },
            ticks: { color: COLORS.muted, font, maxTicksLimit: 5 },
          },
        },
        plugins: {
          legend: { display: false }, // ersatt av knapparna i mallen
          tooltip: {
            backgroundColor: COLORS.tooltip,
            borderColor: COLORS.border,
            borderWidth: 1,
            cornerRadius: 10,
            padding: 10,
            titleColor: COLORS.muted,
            bodyColor: COLORS.text,
            titleFont: { ...font, weight: 'normal' },
            bodyFont: { ...font, size: 12 },
            boxWidth: 8,
            boxHeight: 8,
            boxPadding: 4,
            usePointStyle: true,
            callbacks: {
              label: (item) =>
                `${item.dataset.label}: ${this.formatPrice(item.parsed.y ?? 0)} ${h.currency}`,
            },
          },
        },
      },
    });
  }

  private formatPrice(value: number): string {
    return value.toLocaleString(this.locale, {
      minimumFractionDigits: 2,
      maximumFractionDigits: 2,
    });
  }

  private formatDate(date: string): string {
    return new Date(date).toLocaleDateString('sv-SE', {
      day: 'numeric',
      month: 'short',
      timeZone: 'UTC',
    });
  }

  ngOnDestroy(): void {
    this.chart?.destroy();
  }
}
