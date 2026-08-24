import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatIconModule } from '@angular/material/icon';
import { MatTableModule } from '@angular/material/table';
import { MatTooltipModule } from '@angular/material/tooltip';
import { RouterLink } from '@angular/router';
import { ErroDaApi } from '../nucleo/erro-da-api';
import { Nota, StatusDaNota } from '../nucleo/modelos';
import { ServicoDeNotificacao } from '../nucleo/servico-de-notificacao';
import { BotaoDeImpressao } from './botao-de-impressao';
import { ServicoDeNotas } from './servico-de-notas';

@Component({
  selector: 'app-pagina-de-notas',
  imports: [
    RouterLink, DatePipe, MatTableModule, MatButtonModule, MatButtonToggleModule,
    MatIconModule, MatTooltipModule, BotaoDeImpressao,
  ],
  templateUrl: './pagina-de-notas.html',
  styleUrl: './pagina-de-notas.scss',
})
export class PaginaDeNotas implements OnInit {
  private readonly servico = inject(ServicoDeNotas);
  private readonly notificacao = inject(ServicoDeNotificacao);

  readonly colunas = ['numero', 'status', 'itens', 'criadoEm', 'acoes'];
  readonly notas = signal<Nota[]>([]);
  readonly filtro = signal<StatusDaNota | ''>('');
  readonly carregado = signal(false);

  ngOnInit(): void {
    this.carregar();
  }

  aplicarFiltro(status: StatusDaNota | ''): void {
    this.filtro.set(status);
    this.carregar();
  }

  /** Atualiza a linha no lugar, sem recarregar a lista inteira. */
  aoImprimir(atualizada: Nota): void {
    this.notas.update((lista) =>
      lista.map((n) => (n.id === atualizada.id ? atualizada : n)),
    );
  }

  totalDeItens(nota: Nota): number {
    return nota.itens.reduce((soma, item) => soma + item.quantidade, 0);
  }

  urlDoPdf(nota: Nota): string {
    return this.servico.urlDoPdf(nota.id);
  }

  private carregar(): void {
    this.servico.listar(this.filtro(), 1, 100).subscribe({
      next: (pagina) => {
        this.notas.set(pagina.itens);
        this.carregado.set(true);
      },
      error: (erro: ErroDaApi) => {
        this.carregado.set(true);
        this.notificacao.erro(erro);
      },
    });
  }
}
