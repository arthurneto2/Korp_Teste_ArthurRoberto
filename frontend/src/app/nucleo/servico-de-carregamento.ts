import { Injectable, computed, signal } from '@angular/core';

@Injectable({ providedIn: 'root' })
export class ServicoDeCarregamento {
  private readonly emVoo = signal(0);

  /** Verdadeiro enquanto houver ao menos uma requisição pendente. */
  readonly carregando = computed(() => this.emVoo() > 0);

  iniciar(): void {
    this.emVoo.update((n) => n + 1);
  }

  encerrar(): void {
    this.emVoo.update((n) => Math.max(0, n - 1));
  }
}
