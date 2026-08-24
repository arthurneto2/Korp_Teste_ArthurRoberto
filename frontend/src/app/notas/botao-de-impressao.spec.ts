import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Nota } from '../nucleo/modelos';
import { BotaoDeImpressao } from './botao-de-impressao';

function notaCom(status: Nota['status']): Nota {
  return {
    id: 'abc', numero: 1, status,
    criadoEm: new Date().toISOString(), impressaEm: null, itens: [],
  };
}

describe('BotaoDeImpressao', () => {
  let fixture: ComponentFixture<BotaoDeImpressao>;
  let controlador: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [BotaoDeImpressao],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    fixture = TestBed.createComponent(BotaoDeImpressao);
    controlador = TestBed.inject(HttpTestingController);
  });

  function botao(): HTMLButtonElement {
    return fixture.nativeElement.querySelector('button');
  }

  const respostaDeSucesso = {
    notaFiscalId: 'abc', numero: 1, status: 'Fechada',
    impressaEm: new Date().toISOString(), reaproveitada: false,
  };

  it('deve ficar desabilitado quando a nota está fechada', () => {
    fixture.componentRef.setInput('nota', notaCom('Fechada'));
    fixture.detectChanges();

    expect(botao().disabled).toBe(true);
  });

  it('deve ficar desabilitado enquanto a impressão está em andamento no servidor', () => {
    fixture.componentRef.setInput('nota', notaCom('Processando'));
    fixture.detectChanges();

    expect(botao().disabled).toBe(true);
  });

  it('deve ficar habilitado quando a nota está aberta', () => {
    fixture.componentRef.setInput('nota', notaCom('Aberta'));
    fixture.detectChanges();

    expect(botao().disabled).toBe(false);
  });

  it('deve enviar o header Idempotency-Key e desabilitar durante o processamento', () => {
    fixture.componentRef.setInput('nota', notaCom('Aberta'));
    fixture.detectChanges();

    botao().click();
    fixture.detectChanges();

    expect(botao().disabled).toBe(true);

    const requisicao = controlador.expectOne('/api/faturamento/notas/abc/imprimir');
    expect(requisicao.request.headers.get('Idempotency-Key')).toBeTruthy();

    requisicao.flush(respostaDeSucesso);
    controlador.verify();
  });

  it('deve reenviar a MESMA chave quando a resposta nem chegou', () => {
    fixture.componentRef.setInput('nota', notaCom('Aberta'));
    fixture.detectChanges();

    botao().click();
    fixture.detectChanges();
    const primeira = controlador.expectOne('/api/faturamento/notas/abc/imprimir');
    const chave = primeira.request.headers.get('Idempotency-Key');
    // Falha de conexão: o débito pode ter ocorrido sem que soubéssemos.
    primeira.error(new ProgressEvent('erro de rede'), { status: 0, statusText: 'Unknown Error' });
    fixture.detectChanges();

    expect(botao().disabled).toBe(false);

    botao().click();
    fixture.detectChanges();
    const segunda = controlador.expectOne('/api/faturamento/notas/abc/imprimir');

    expect(segunda.request.headers.get('Idempotency-Key')).toBe(chave);
    segunda.flush(respostaDeSucesso);
  });

  it('deve gerar chave NOVA quando o servidor respondeu a falha', () => {
    fixture.componentRef.setInput('nota', notaCom('Aberta'));
    fixture.detectChanges();

    botao().click();
    fixture.detectChanges();
    const primeira = controlador.expectOne('/api/faturamento/notas/abc/imprimir');
    const chave = primeira.request.headers.get('Idempotency-Key');
    // O Faturamento respondeu: aquela tentativa já foi compensada e encerrada.
    primeira.flush(
      { codigo: 'estoque_indisponivel', detail: 'indisponível' },
      { status: 503, statusText: 'Service Unavailable' },
    );
    fixture.detectChanges();

    botao().click();
    fixture.detectChanges();
    const segunda = controlador.expectOne('/api/faturamento/notas/abc/imprimir');

    expect(segunda.request.headers.get('Idempotency-Key')).not.toBe(chave);
    segunda.flush(respostaDeSucesso);
  });

  it('deve emitir a nota atualizada ao concluir a impressão', () => {
    fixture.componentRef.setInput('nota', notaCom('Aberta'));
    fixture.detectChanges();

    const emitidas: Nota[] = [];
    fixture.componentInstance.impressa.subscribe((n) => emitidas.push(n));

    botao().click();
    fixture.detectChanges();
    controlador.expectOne('/api/faturamento/notas/abc/imprimir').flush(respostaDeSucesso);

    expect(emitidas.length).toBe(1);
    expect(emitidas[0].status).toBe('Fechada');
    expect(emitidas[0].impressaEm).toBeTruthy();
  });
});
