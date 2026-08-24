import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { Produto } from '../nucleo/modelos';
import { ServicoDeProdutos } from './servico-de-produtos';

/** O projeto é zoneless: fakeAsync/tick não existem sem zone.js. */
const esperar = (ms: number) => new Promise((resolver) => setTimeout(resolver, ms));

describe('ServicoDeProdutos', () => {
  let servico: ServicoDeProdutos;
  let controlador: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    servico = TestBed.inject(ServicoDeProdutos);
    controlador = TestBed.inject(HttpTestingController);
  });

  afterEach(() => controlador.verify());

  it('deve montar a URL de listagem com busca e paginação', () => {
    servico.listar('parafuso', 2, 10).subscribe();

    const requisicao = controlador.expectOne(
      (r) => r.url === '/api/estoque/produtos'
        && r.params.get('busca') === 'parafuso'
        && r.params.get('pagina') === '2',
    );
    requisicao.flush({ itens: [], total: 0, pagina: 2, tamanho: 10 });
  });

  it('não deve enviar o parâmetro de busca quando o termo está vazio', () => {
    servico.listar('   ').subscribe();

    const requisicao = controlador.expectOne(
      (r) => r.url === '/api/estoque/produtos' && !r.params.has('busca'),
    );
    requisicao.flush({ itens: [], total: 0, pagina: 1, tamanho: 20 });
  });

  it('deve aplicar debounce e cancelar a busca anterior', async () => {
    const termo = new Subject<string>();
    const recebidos: Produto[][] = [];
    servico.buscarPorTermo(termo).subscribe((p) => recebidos.push(p));

    termo.next('par');
    await esperar(100);
    termo.next('parafuso');   // dentro da janela de debounce: cancela a anterior
    await esperar(350);

    // Uma única requisição chega ao servidor — switchMap descartou a primeira.
    const requisicoes = controlador.match((r) => r.url === '/api/estoque/produtos');
    expect(requisicoes.length).toBe(1);
    expect(requisicoes[0].request.params.get('busca')).toBe('parafuso');

    requisicoes[0].flush({ itens: [], total: 0, pagina: 1, tamanho: 20 });
    expect(recebidos.length).toBe(1);
  });
});
