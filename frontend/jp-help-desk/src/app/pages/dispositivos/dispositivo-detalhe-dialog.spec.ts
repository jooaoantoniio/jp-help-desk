import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA } from '@angular/material/dialog';
import { provideRouter } from '@angular/router';
import { Dispositivo } from '../../models/dispositivo';
import { DispositivoDetalheDados, DispositivoDetalheDialog, INDICE_ABA } from './dispositivo-detalhe-dialog';

describe('DispositivoDetalheDialog', () => {
  const dispositivo = {
    id: '11111111-1111-1111-1111-111111111111',
    hostname: 'PC-RECEPCAO',
    ativo: true,
    online: true,
    tipoInstalacao: 'Client',
  } as Dispositivo;

  it('o índice de cada aba atalho aponta para a aba com esse nome', () => {
    const dados: DispositivoDetalheDados = { dispositivo, ehAdmin: false };
    TestBed.configureTestingModule({
      imports: [DispositivoDetalheDialog],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: MAT_DIALOG_DATA, useValue: dados }],
    });
    const fixture = TestBed.createComponent(DispositivoDetalheDialog);
    fixture.detectChanges();

    const rotulos = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('[role=tab]'))
      .map((aba) => aba.textContent?.trim());
    expect(rotulos[INDICE_ABA.informacoes]).toBe('Informações');
    expect(rotulos[INDICE_ABA['acesso-remoto']]).toBe('Acesso remoto');
  });
});
