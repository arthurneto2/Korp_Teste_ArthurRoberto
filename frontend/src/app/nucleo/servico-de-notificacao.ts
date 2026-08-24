import { Injectable, inject } from '@angular/core';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ErroDaApi } from './erro-da-api';

@Injectable({ providedIn: 'root' })
export class ServicoDeNotificacao {
  private readonly snackBar = inject(MatSnackBar);

  sucesso(mensagem: string): void {
    this.snackBar.open(mensagem, 'Fechar', {
      duration: 4000,
      panelClass: 'notificacao-sucesso',
    });
  }

  /** A mensagem já vem pronta do backend — aqui só decidimos a apresentação. */
  erro(erro: ErroDaApi): void {
    this.snackBar.open(erro.mensagem, 'Fechar', {
      duration: erro.ehRetentavel ? 8000 : 6000,
      panelClass: 'notificacao-erro',
    });
  }
}
