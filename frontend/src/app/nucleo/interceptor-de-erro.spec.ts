import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ErroDaApi } from './erro-da-api';
import { interceptorDeErro } from './interceptor-de-erro';

describe('interceptorDeErro', () => {
  let http: HttpClient;
  let controlador: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([interceptorDeErro])),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpClient);
    controlador = TestBed.inject(HttpTestingController);
  });

  afterEach(() => controlador.verify());

  /** Captura o erro emitido pela requisição, para o teste poder inspecioná-lo. */
  function erroDe(url: string): Promise<ErroDaApi> {
    return new Promise<ErroDaApi>((resolver, rejeitar) => {
      http.get(url).subscribe({
        next: () => rejeitar(new Error('a requisição deveria ter falhado')),
        error: (erro: ErroDaApi) => resolver(erro),
      });
    });
  }

  it('deve traduzir ProblemDetails de saldo insuficiente em ErroDaApi tipado', async () => {
    const promessa = erroDe('/api/faturamento/notas');

    controlador.expectOne('/api/faturamento/notas').flush(
      {
        codigo: 'saldo_insuficiente',
        detail: 'Saldo insuficiente para o produto PAR-M8.',
        status: 422,
        disponivel: 1,
        solicitado: 5,
      },
      { status: 422, statusText: 'Unprocessable Entity' },
    );

    const erro = await promessa;
    expect(erro).toBeInstanceOf(ErroDaApi);
    expect(erro.codigo).toBe('saldo_insuficiente');
    expect(erro.mensagem).toBe('Saldo insuficiente para o produto PAR-M8.');
    expect(erro.status).toBe(422);
    expect(erro.disponivel).toBe(1);
    expect(erro.solicitado).toBe(5);
    expect(erro.ehRetentavel).toBe(false);
  });

  it('deve marcar 503 como retentável', async () => {
    const promessa = erroDe('/api/faturamento/notas');

    controlador.expectOne('/api/faturamento/notas').flush(
      { codigo: 'estoque_indisponivel', detail: 'O serviço de estoque está indisponível.' },
      { status: 503, statusText: 'Service Unavailable' },
    );

    const erro = await promessa;
    expect(erro.codigo).toBe('estoque_indisponivel');
    expect(erro.ehRetentavel).toBe(true);
  });

  it('deve produzir mensagem legível quando a resposta não é ProblemDetails', async () => {
    const promessa = erroDe('/api/faturamento/notas');

    controlador.expectOne('/api/faturamento/notas')
      .flush('<html>erro</html>', { status: 500, statusText: 'Internal Server Error' });

    const erro = await promessa;
    expect(erro.codigo).toBe('erro_desconhecido');
    expect(erro.mensagem).toBeTruthy();
    expect(erro.ehRetentavel).toBe(false);
  });

  it('deve tratar falha de conexão como erro sem_conexao', async () => {
    const promessa = erroDe('/api/faturamento/notas');

    controlador.expectOne('/api/faturamento/notas')
      .error(new ProgressEvent('erro de rede'), { status: 0, statusText: 'Unknown Error' });

    const erro = await promessa;
    expect(erro.codigo).toBe('sem_conexao');
    expect(erro.ehRetentavel).toBe(true);
  });
});
