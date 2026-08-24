import { Component, EventEmitter, Input, Output, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ErroDaApi } from '../nucleo/erro-da-api';
import { Nota } from '../nucleo/modelos';
import { ServicoDeNotificacao } from '../nucleo/servico-de-notificacao';
import { ServicoDeNotas } from './servico-de-notas';

@Component({
  selector: 'app-botao-de-impressao',
  imports: [MatButtonModule, MatIconModule, MatProgressSpinnerModule, MatTooltipModule],
  templateUrl: './botao-de-impressao.html',
  styleUrl: './botao-de-impressao.scss',
})
export class BotaoDeImpressao {
  private readonly servico = inject(ServicoDeNotas);
  private readonly notificacao = inject(ServicoDeNotificacao);

  @Input({ required: true }) nota!: Nota;
  @Output() readonly impressa = new EventEmitter<Nota>();

  readonly processando = signal(false);

  /**
   * A chave representa UMA tentativa do usuário. Ela só é reenviada quando o
   * resultado é desconhecido — a resposta não chegou. Nesse caso o débito pode
   * ter ocorrido, e repetir a chave é o que impede a segunda baixa.
   *
   * Quando o Faturamento responde, ele já compensou e fechou aquela tentativa:
   * insistir na mesma chave devolveria 409. Aí a próxima tentativa é nova, e
   * ganha chave nova.
   */
  private chaveDaTentativa: string | null = null;

  get podeImprimir(): boolean {
    return this.nota.status === 'Aberta' && !this.processando();
  }

  get textoDeAjuda(): string {
    if (this.nota.status === 'Fechada') return 'Esta nota já foi impressa.';
    if (this.nota.status === 'Processando') return 'A impressão está em andamento.';
    return 'Imprimir a nota, fechá-la e baixar o saldo dos produtos.';
  }

  imprimir(): void {
    if (!this.podeImprimir) return;

    this.chaveDaTentativa ??= crypto.randomUUID();
    this.processando.set(true);

    this.servico.imprimir(this.nota.id, this.chaveDaTentativa).subscribe({
      next: (resultado) => {
        this.processando.set(false);
        this.chaveDaTentativa = null;

        this.notificacao.sucesso(
          resultado.reaproveitada
            ? `A nota ${resultado.numero} já havia sido impressa.`
            : `Nota ${resultado.numero} impressa. Saldos atualizados.`,
        );

        this.impressa.emit({
          ...this.nota,
          status: resultado.status,
          impressaEm: resultado.impressaEm,
        });
      },
      error: (erro: ErroDaApi) => {
        this.processando.set(false);
        // status 0 = a resposta nunca chegou. Só nesse caso a chave é mantida.
        if (erro.status !== 0) this.chaveDaTentativa = null;
        this.notificacao.erro(erro);
      },
    });
  }
}
