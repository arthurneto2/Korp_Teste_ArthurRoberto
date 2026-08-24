import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { App } from './app';
import { ServicoDeCarregamento } from './nucleo/servico-de-carregamento';

describe('App', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
  });

  it('deve montar o shell com a navegação principal', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();

    const elemento = fixture.nativeElement as HTMLElement;
    expect(elemento.querySelector('.titulo')?.textContent).toContain('Korp');
    expect(elemento.querySelectorAll('nav a').length).toBe(2);
  });

  it('deve mostrar a barra de progresso enquanto houver requisição pendente', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const elemento = fixture.nativeElement as HTMLElement;

    expect(elemento.querySelector('mat-progress-bar')).toBeNull();

    TestBed.inject(ServicoDeCarregamento).iniciar();
    await fixture.whenStable();

    expect(elemento.querySelector('mat-progress-bar')).not.toBeNull();
  });
});
