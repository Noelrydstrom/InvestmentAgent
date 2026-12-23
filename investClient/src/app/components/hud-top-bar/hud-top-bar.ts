import { Component, OnDestroy, computed, signal } from '@angular/core';

@Component({
  selector: 'app-hud-top-bar',
  standalone: true,
  imports: [],
  templateUrl: './hud-top-bar.html',
  styleUrl: './hud-top-bar.scss'
})
export class HudTopBarComponent implements OnDestroy {

  now = signal(new Date());

  time = computed(() =>
    this.now().toLocaleTimeString('sv-SE', { hour: '2-digit', minute: '2-digit' })
  );

  date = computed(() =>
    this.now().toLocaleDateString('sv-SE', { weekday: 'long', day: 'numeric', month: 'long' })
  );

  private timer = setInterval(() => this.now.set(new Date()), 1000);

  ngOnDestroy(): void {
    clearInterval(this.timer);
  }
}
