import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { PerfilUsuario } from '../../models/enums';
import { Dispositivo } from '../../models/dispositivo';
import { AuthService } from '../../services/auth.service';
import { Dispositivos, INTERVALO_ATUALIZACAO_MS } from './dispositivos';

describe('Dispositivos', () => {
  const agora = new Date();
  const base: Dispositivo = {
    id: '11111111-1111-1111-1111-111111111111',
    hostname: 'SRV-ARQUIVOS01',
    dominio: 'empresa.local',
    sistemaOperacional: 'Microsoft Windows Server 2022 Datacenter',
    versaoSistema: '10.0.20348.2700',
    tipoInstalacao: 'Server Core',
    arquitetura: 'X64',
    versaoAgente: '1.0.0',
    online: true,
    ultimoContatoEm: new Date(agora.getTime() - 5 * 60_000).toISOString(),
    ultimoIp: '10.0.0.15',
    registradoEm: '2026-12-01T10:00:00Z',
    ativo: true,
    revogadoEm: null,
    impressaoDigitalChave: 'a'.repeat(64),
    terminalRemotoHabilitado: false,
    acessoNaoAssistidoHabilitado: false,
    gerenciamentoRemotoHabilitado: false,
    transferenciaArquivosHabilitado: false,
    sessoesWindows: [],
  };
  const offline: Dispositivo = { ...base, id: '22222222-2222-2222-2222-222222222222', hostname: 'PC-RECEPCAO', online: false, tipoInstalacao: 'Client' };

  async function abrir(perfil: PerfilUsuario, itens: Dispositivo[] = [base, offline]) {
    TestBed.configureTestingModule({
      imports: [Dispositivos],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { temPerfil: (...perfis: PerfilUsuario[]) => perfis.includes(perfil) } },
      ],
    });
    const fixture = TestBed.createComponent(Dispositivos);
    const http = TestBed.inject(HttpTestingController);
    const html = fixture.nativeElement as HTMLElement;

    const responder = async () => {
      TestBed.tick();
      http.expectOne((r) => r.url === '/api/dispositivos')
        .flush({ itens, pagina: 1, tamanhoPagina: 20, totalItens: itens.length, totalPaginas: 1 });
      http.expectOne('/api/dispositivos/resumo').flush({ total: 2, online: 1, offline: 1 });
      await fixture.whenStable();
      fixture.detectChanges();
    };

    await responder();
    return { fixture, html, http, responder };
  }

  it('mostra resumo, status, sistema e tempo desde o último contato', async () => {
    const { html } = await abrir('TECNICO');

    expect(html.querySelector('[data-testid=resumo-online]')?.textContent?.trim()).toBe('1');
    expect(html.querySelector('[data-testid=resumo-offline]')?.textContent?.trim()).toBe('1');
    const linhas = html.querySelectorAll('tr.mat-mdc-row');
    expect(linhas).toHaveLength(2);
    expect(linhas[0].textContent).toContain('SRV-ARQUIVOS01');
    expect(linhas[0].textContent).toContain('Online');
    expect(linhas[0].textContent).toContain('Server Core');
    expect(linhas[0].textContent).toContain('há 5 min');
    expect(linhas[1].textContent).toContain('Offline');
  });

  it('TECNICO consulta, mas não vê tokens de instalação nem revogação', async () => {
    const { html } = await abrir('TECNICO');

    expect(html.textContent).not.toContain('Tokens de instalação');
    expect(html.querySelector('[aria-label^="Revogar"]')).toBeNull();
    expect(html.querySelector('[aria-label="Detalhes de SRV-ARQUIVOS01"]')).not.toBeNull();
  });

  it('ADMIN vê tokens e revogação (exceto em computador já revogado)', async () => {
    const revogado: Dispositivo = { ...base, id: '33333333-3333-3333-3333-333333333333', hostname: 'PC-ANTIGO', ativo: false, online: false };
    const { html } = await abrir('ADMIN', [base, revogado]);

    expect(html.textContent).toContain('Tokens de instalação');
    expect(html.querySelector('[aria-label="Revogar SRV-ARQUIVOS01"]')).not.toBeNull();
    expect(html.querySelector('[aria-label="Revogar PC-ANTIGO"]')).toBeNull();
    expect(html.textContent).toContain('Revogado');
  });

  it('botão de acesso remoto abre os detalhes já na aba "Acesso remoto" (não aparece em revogado)', async () => {
    const revogado: Dispositivo = { ...base, id: '33333333-3333-3333-3333-333333333333', hostname: 'PC-ANTIGO', ativo: false, online: false };
    const { html } = await abrir('TECNICO', [base, revogado]);
    const abrirDialogo = vi.spyOn(TestBed.inject(MatDialog), 'open').mockReturnValue({} as never);

    expect(html.querySelector('[aria-label="Acesso remoto a PC-ANTIGO"]')).toBeNull();
    (html.querySelector('[aria-label="Acesso remoto a SRV-ARQUIVOS01"]') as HTMLButtonElement).click();

    expect(abrirDialogo).toHaveBeenCalledOnce();
    expect(abrirDialogo.mock.calls[0][1]?.data).toEqual({ dispositivo: base, ehAdmin: false, aba: 'acesso-remoto' });
  });

  it('atualiza o status sozinho a cada 15 segundos', async () => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    try {
      const { http, responder } = await abrir('TECNICO');

      vi.advanceTimersByTime(INTERVALO_ATUALIZACAO_MS);
      await responder(); // nova consulta da lista e do resumo

      http.verify();
    } finally {
      vi.useRealTimers();
    }
  });
});
