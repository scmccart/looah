# Writes Wide.cs: run `python gen_wide.py` from this folder.
out = ['// Wide objects for the __index dispatch comparison (tasks 6.3/6.4). Written by gen_wide.py; edit that, not this file.',
       'using Looah.Spikes.Interop;', '', 'namespace Looah.Spikes.Samples;', '']
for n in (4, 16, 64):
    for s in ('Switch', 'Frozen', 'Interned'):
        out += [f'[LuaObject(Dispatch = LuaDispatch.{s})]', f'public partial class Wide{n}{s}', '{']
        for i in range(n):
            out += [f'    [LuaMember("f{i}")]', f'    public double F{i} {{ get; set; }} = {i};', '']
        out += ['    [LuaMember("sum")]', '    public double Sum() => ' + ' + '.join(f'F{i}' for i in range(n)) + ';', '}', '']
open('Wide.cs', 'w', encoding='utf-8', newline='\n').write('\n'.join(out))
