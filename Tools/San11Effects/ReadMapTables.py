"""Run in IDAPython on a copy of the project's PK TC database. Read only."""
import ida_nalt
import ida_bytes
import idc
import json

assert ida_nalt.retrieve_input_file_sha256().hex() == 'e42248176c687fbaf127250df3bd73d3dceb84394194674b5e1663f9dfdec391'

def target(jump,index):
    table=idc.get_operand_value(jump,0)
    addr=ida_bytes.get_dword(table+index*4)
    assert idc.print_insn_mnem(addr)=='mov' and idc.print_operand(addr,0)=='eax',hex(addr)
    return idc.get_operand_value(addr,1)
def lookup(kind,idx,jump):
    return target(jump,ida_bytes.get_byte(idx+kind-8))
mappings=[]
for i in range(3,60):
    if 25<=i<=27: continue
    obj=target(0x59f7df,i)
    if obj<8 or obj>81: continue
    normal=lookup(obj,0x41bed0,0x41bd68)
    building=lookup(obj,0x41bf64,0x41bf34)
    if normal!=244 or building!=244:
        mappings.append([i,obj,normal,building])

assert len(mappings) == 34
print(json.dumps(mappings))
