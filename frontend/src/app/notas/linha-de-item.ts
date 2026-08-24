import { Component, Input, OnChanges, SimpleChanges, signal } from '@angular/core';
import { Produto } from '../nucleo/modelos';

/**
 * Componente de apresentação, sem estado próprio de negócio. Usa ngOnChanges
 * porque precisa recalcular a projeção de saldo sempre que a quantidade ou o
 * produto mudam — e ambos chegam por @Input.
 */
@Component({
  selector: 'app-linha-de-item',
  imports: [],
  templateUrl: './linha-de-item.html',
  styleUrl: './linha-de-item.scss',
})
export class LinhaDeItem implements OnChanges {
  @Input({ required: true }) produto!: Produto | null;
  @Input({ required: true }) quantidade!: number;

  readonly saldoProjetado = signal<number | null>(null);
  readonly saldoInsuficiente = signal(false);

  ngOnChanges(mudancas: SimpleChanges): void {
    if (!('produto' in mudancas) && !('quantidade' in mudancas)) return;

    if (!this.produto || !this.quantidade) {
      this.saldoProjetado.set(null);
      this.saldoInsuficiente.set(false);
      return;
    }

    const projetado = this.produto.saldo - this.quantidade;
    this.saldoProjetado.set(projetado);
    this.saldoInsuficiente.set(projetado < 0);
  }
}
