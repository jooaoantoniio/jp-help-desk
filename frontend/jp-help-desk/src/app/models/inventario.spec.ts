import { filtrarSoftwares, formatarBytes, percentualUso, Software } from './inventario';

describe('inventario', () => {
  it('formata bytes em base 1024 como o Explorador de Arquivos', () => {
    expect(formatarBytes(0)).toBe('0 B');
    expect(formatarBytes(512)).toBe('512 B');
    expect(formatarBytes(16 * 1024 ** 3)).toBe('16 GB');
    expect(formatarBytes(1.5 * 1024 ** 3)).toBe('1,5 GB');
    expect(formatarBytes(500_000_000_000)).toBe('466 GB'); // SSD "de 500 GB" visto pelo Windows
    expect(formatarBytes(2 * 1024 ** 4)).toBe('2 TB');
    expect(formatarBytes(null)).toBe('–');
    expect(formatarBytes(-1)).toBe('–');
  });

  it('calcula o percentual usado do volume', () => {
    expect(percentualUso({ tamanhoBytes: 100, livreBytes: 25 })).toBe(75);
    expect(percentualUso({ tamanhoBytes: 100, livreBytes: 100 })).toBe(0);
    expect(percentualUso({ tamanhoBytes: 0, livreBytes: 0 })).toBe(0);
    expect(percentualUso({ tamanhoBytes: 100, livreBytes: 150 })).toBe(0); // dado inconsistente não vira negativo
  });

  it('filtra programas por nome ou fabricante sem diferenciar maiúsculas e acentos', () => {
    const lista: Software[] = [
      { nome: 'Google Chrome', versao: '131', fabricante: 'Google LLC', instaladoEm: null, escopo: 'Máquina', arquitetura: '64 bits' },
      { nome: 'Calculadora Científica', versao: '1', fabricante: 'Árvore Ltda', instaladoEm: null, escopo: 'Usuário', arquitetura: null },
    ];

    expect(filtrarSoftwares(lista, 'chrome').map((s) => s.nome)).toEqual(['Google Chrome']);
    expect(filtrarSoftwares(lista, 'cientifica').map((s) => s.nome)).toEqual(['Calculadora Científica']);
    expect(filtrarSoftwares(lista, 'ARVORE').map((s) => s.nome)).toEqual(['Calculadora Científica']);
    expect(filtrarSoftwares(lista, '  ')).toHaveLength(2);
  });
});
