import { HttpErrorResponse } from '@angular/common/http';

/**
 * Erro de domínio do ponto de vista do frontend. Nasce da tradução do
 * ProblemDetails (RFC 7807) devolvido pelo backend, de modo que os componentes
 * nunca precisem conhecer status HTTP.
 */
export class ErroDaApi extends Error {
  constructor(
    readonly codigo: string,
    readonly mensagem: string,
    readonly status: number,
    readonly correlationId: string | null = null,
    readonly disponivel: number | null = null,
    readonly solicitado: number | null = null,
  ) {
    super(mensagem);
    this.name = 'ErroDaApi';
  }

  /** Só faz sentido oferecer "tentar de novo" quando a causa é transitória. */
  get ehRetentavel(): boolean {
    return this.status === 503 || this.status === 504 || this.status === 0;
  }

  static de(resposta: HttpErrorResponse): ErroDaApi {
    const corpo = resposta.error;

    if (corpo && typeof corpo === 'object' && typeof corpo.codigo === 'string') {
      return new ErroDaApi(
        corpo.codigo,
        corpo.detail ?? corpo.title ?? 'A operação não pôde ser concluída.',
        resposta.status,
        corpo.correlationId ?? null,
        corpo.disponivel ?? null,
        corpo.solicitado ?? null,
      );
    }

    if (resposta.status === 0) {
      return new ErroDaApi(
        'sem_conexao',
        'Não foi possível se comunicar com o servidor. Verifique sua conexão.',
        0,
      );
    }

    return new ErroDaApi(
      'erro_desconhecido',
      `Ocorreu um erro inesperado (HTTP ${resposta.status}).`,
      resposta.status,
    );
  }
}
