import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MatDialogRef } from '@angular/material/dialog';
import { TokenRegistro } from '../../models/dispositivo';
import { TokensRegistroDialog } from './tokens-registro-dialog';

describe('TokensRegistroDialog', () => {
  const tokenSalvo: TokenRegistro = {
    id: 3,
    descricao: 'Notebooks do financeiro',
    prefixo: 'jpa_AbCdEf',
    usosMaximos: 5,
    usos: 0,
    criadoEm: '2026-12-09T12:00:00Z',
    expiraEm: '2030-12-10T12:00:00Z',
    revogadoEm: null,
    criadoPor: { id: 1, nome: 'Administrador' },
    valido: true,
  };

  async function abrir() {
    TestBed.configureTestingModule({
      imports: [TokensRegistroDialog],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: MatDialogRef, useValue: { close: vi.fn(), disableClose: false } },
      ],
    });
    const fixture = TestBed.createComponent(TokensRegistroDialog);
    const http = TestBed.inject(HttpTestingController);
    // tick() dispara a requisição do rxResource; whenStable() esperaria ela terminar (impasse).
    TestBed.tick();
    http.expectOne({ method: 'GET', url: '/api/dispositivos/tokens-registro' }).flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    const html = fixture.nativeElement as HTMLElement;
    const digitar = (controle: string, valor: string) => {
      const input = html.querySelector<HTMLInputElement>(`input[formcontrolname=${controle}]`)!;
      input.value = valor;
      input.dispatchEvent(new Event('input'));
    };
    const enviar = () => {
      html.querySelector('form')!.dispatchEvent(new Event('submit'));
      fixture.detectChanges();
    };
    return { fixture, html, http, digitar, enviar };
  }

  it('cria o token com os dados informados e mostra o valor uma única vez', async () => {
    const { fixture, html, http, digitar, enviar } = await abrir();
    digitar('descricao', '  Notebooks do financeiro ');
    digitar('validadeHoras', '48');
    digitar('usosMaximos', '5');

    enviar();

    const req = http.expectOne({ method: 'POST', url: '/api/dispositivos/tokens-registro' });
    expect(req.request.body).toEqual({ descricao: 'Notebooks do financeiro', validadeHoras: 48, usosMaximos: 5 });
    req.flush({ token: 'jpa_AbCdEf-valor-completo-secreto', dados: tokenSalvo });
    TestBed.tick();
    http.expectOne({ method: 'GET', url: '/api/dispositivos/tokens-registro' }).flush([tokenSalvo]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(html.querySelector('[data-testid=token-criado]')?.textContent).toBe('jpa_AbCdEf-valor-completo-secreto');
    expect(html.textContent).toContain('não será exibido novamente');
    expect(html.querySelector('[data-testid=comando-instalacao]')?.textContent).toBe(
      `JpHelpDeskAgentSetup.exe /quiet SERVIDOR_URL=${window.location.origin} TOKEN_REGISTRO=jpa_AbCdEf-valor-completo-secreto`,
    );
    // Na lista aparece só o prefixo.
    expect(html.querySelector('.lista')?.textContent).toContain('jpa_AbCdEf…');
    expect(html.querySelector('.lista')?.textContent).not.toContain('valor-completo-secreto');

    // "Criar outro token" esconde o valor: não há como vê-lo de novo.
    const outro = [...html.querySelectorAll('button')].find((b) => b.textContent?.includes('Criar outro token'))!;
    outro.click();
    fixture.detectChanges();
    expect(html.querySelector('[data-testid=token-criado]')).toBeNull();
    expect(html.querySelector('[data-testid=comando-instalacao]')).toBeNull();
    expect(html.textContent).not.toContain('valor-completo-secreto');
  });

  it('não envia com descrição curta nem com validade fora do limite', async () => {
    const { html, http, digitar, enviar } = await abrir();
    digitar('descricao', 'ab');
    digitar('validadeHoras', '721');

    enviar();

    http.expectNone({ method: 'POST', url: '/api/dispositivos/tokens-registro' });
    expect(html.textContent).toContain('Use pelo menos 3 caracteres.');
    expect(html.textContent).toContain('Entre 1 e 720 horas.');
  });
});
