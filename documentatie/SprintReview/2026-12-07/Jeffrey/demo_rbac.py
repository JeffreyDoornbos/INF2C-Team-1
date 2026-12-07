#!/usr/bin/env python3
"""Bereid de lokale RBAC-demo voor en controleer echte HTTP-antwoorden. Nooit tegen de VPS uitvoeren."""
import argparse
import json
from pathlib import Path
import time
import urllib.error
import urllib.parse
import urllib.request

DEFAULT_SECRET_DIR = Path.home() / '.codex/local-cargohub/sprint-review-20261207'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--base-url', default='http://localhost:5268/api/v2')
    parser.add_argument('--root-key-file', type=Path, default=Path.home()/'.codex/local-cargohub/jeffrey-swagger-key.txt')
    parser.add_argument('--root-account-id', type=int, default=1)
    parser.add_argument('--prepare', action='store_true', help='Maak fictieve demoaccounts en bewaar de sleutels uitsluitend lokaal.')
    parser.add_argument('--results', type=Path, default=Path(__file__).with_name('demo-resultaten.json'))
    args = parser.parse_args()
    base = args.base_url.rstrip('/')
    target = urllib.parse.urlparse(base)
    if target.hostname not in {'localhost', '127.0.0.1'} or target.scheme not in {'http', 'https'} or target.username:
        parser.error('Alleen een lokale API is toegestaan.')
    root = args.root_key_file.read_text().strip()
    secret_dir = DEFAULT_SECRET_DIR
    secret_dir.mkdir(parents=True, mode=0o700, exist_ok=True)
    secret_dir.chmod(0o700)
    credential_path = secret_dir/'accounts.json'
    credentials = json.loads(credential_path.read_text()) if credential_path.exists() else {}

    def request(method, path, key=None, body=None):
        data = json.dumps(body).encode() if body is not None else None
        headers = {'Accept':'application/json'}
        if data is not None: headers['Content-Type'] = 'application/json'
        if key: headers['API_KEY'] = key
        req = urllib.request.Request(base + path, data=data, headers=headers, method=method)
        start = time.perf_counter()
        try: response = urllib.request.urlopen(req, timeout=15)
        except urllib.error.HTTPError as error: response = error
        with response:
            raw = response.read().decode()
            result = json.loads(raw) if raw else None
            return response.status, result, round((time.perf_counter()-start)*1000, 1)

    def require(method, path, expected, key=None, body=None):
        status, result, _ = request(method, path, key, body)
        if status != expected:
            raise RuntimeError(f'{method} {path}: verwacht {expected}, ontvangen {status}.')
        return result

    def save_secret(name, secret):
        path = secret_dir/(name+'.key')
        path.write_text(secret+'\n')
        path.chmod(0o600)

    if args.prepare:
        root_account = {'id':args.root_account_id}
        for role in ['admin','user']:
            email = f'sprint-{role}-20261207@example.invalid'
            manager = root if role=='admin' else credentials['admin']['key']
            accounts = require('GET','/accounts',200,manager)
            account = next((a for a in accounts if a['email']==email),None)
            if account is None:
                account = require('POST','/accounts',201,manager,{'name':f'Sprintdemo {role}','email':email,'role':role})
            if not account['is_active']:
                account = require('PUT',f'/accounts/{account["id"]}',200,manager,{'name':account['name'],'email':email,'role':role,'is_active':True})
            previous = credentials.get(role,{})
            usable = previous.get('key') and previous.get('account_id')==account['id'] and request('GET','/warehouses',previous['key'])[0]==200
            if not usable:
                key = require('PUT' if role=='user' else 'POST',f'/api_keys/{account["id"]}' + ('/replace' if role=='user' else ''),201,manager,{'app':f'Sprintdemo {role}','endpoint_access':{'*':{'*':True}}})
                credentials[role]={'key':key['api_key'],'key_id':key['id'],'account_id':account['id'],'email':email,'name':account['name']}
            save_secret(role,credentials[role]['key'])
        limited = credentials.get('limited',{})
        if not limited.get('key') or request('GET','/warehouses',limited['key'])[0]!=200:
            key = require('POST',f'/api_keys/{root_account["id"]}',201,root,{'app':'Sprintdemo beperkte root','endpoint_access':{'warehouses':{'GET':True}}})
            credentials['limited']={'key':key['api_key'],'key_id':key['id'],'account_id':root_account['id']}
        save_secret('limited',credentials['limited']['key'])
        save_secret('root',root)
        credential_path.write_text(json.dumps(credentials,indent=2)+'\n')
        credential_path.chmod(0o600)
        print('Lokale demoaccounts en sleutels staan klaar. Sleutels staan buiten de repository.')

    if not all(name in credentials for name in ['admin','user','limited']):
        parser.error('Voer eerst uit met --prepare.')
    results = []
    def check(label, method, path, expected, key=None, body=None):
        status, data, elapsed = request(method,path,key,body)
        passed = status==expected
        results.append({'controle':label,'methode':method,'pad':path,'verwacht':expected,'ontvangen':status,'geslaagd':passed,'duur_ms':elapsed})
        print(f'{"OK" if passed else "FOUT"} | {status} | {label}')
        if not passed: raise RuntimeError('Demo gestopt: een controle faalde.')
        return data

    user,admin,limited = (credentials[name]['key'] for name in ['user','admin','limited'])
    group_id = 190071207
    try:
        check('Publieke healthcheck','GET','/health',200)
        check('Zonder sleutel geen bedrijfsgegevens','GET','/warehouses',401)
        check('Ongeldige sleutel geeft geen toegang','GET','/warehouses',401,'invalid-demo-key')
        check('Jeffrey kan als root accounts bekijken','GET','/accounts',200,root)
        check('User mag bedrijfsgegevens lezen','GET','/warehouses',200,user)
        check('User mag geen accountbeheer uitvoeren','GET','/accounts',403,user)
        check('User mag niet schrijven','POST','/item_groups',403,user,{'id':group_id,'name':'Geweigerd','description':'Sprintdemo'})
        check('Admin mag bedrijfsgegevens lezen','GET','/warehouses',200,admin)
        check('Admin kan useraccounts bekijken','GET','/accounts',200,admin)
        check('Root kan users niet rechtstreeks beheren','GET',f'/accounts/{credentials["user"]["account_id"]}',403,root)
        check('Admin kan het useraccount ophalen','GET',f'/accounts/{credentials["user"]["account_id"]}',200,admin)
        check('Admin kan geen root-account maken','POST','/accounts',403,admin,{'name':'Verboden','email':'forbidden@example.invalid','role':'root'})
        if require('GET',f'/item_groups/{group_id}',200,root) is not None:
            raise RuntimeError('Demo-ID is bezet; er worden geen bestaande records overschreven.')
        try:
            check('Admin maakt een tijdelijke artikelgroep','POST','/item_groups',201,admin,{'id':group_id,'name':'Sprintdemo Jeffrey','description':'Tijdelijk demorecord'})
            check('Nieuwe artikelgroep is opgeslagen','GET',f'/item_groups/{group_id}',200,admin)
            check('Admin kan de artikelgroep wijzigen','PUT',f'/item_groups/{group_id}',200,admin,{'name':'Sprintdemo gewijzigd','description':'Tijdelijk demorecord'})
        finally:
            check('Admin ruimt eigen demorecord op','DELETE',f'/item_groups/{group_id}',200,admin)
        check('Beperkte root-sleutel mag warehouses lezen','GET','/warehouses',200,limited)
        check('Beperkte root-sleutel mag geen accounts bekijken','GET','/accounts',403,limited)
        account = credentials['user']
        check('Een tweede actieve usersleutel wordt geweigerd','POST',f'/api_keys/{account["account_id"]}',409,admin,{'app':'Tweede sleutel','endpoint_access':{'*':{'*':True}}})
        replacement = check('Admin vervangt de usersleutel atomair','PUT',f'/api_keys/{account["account_id"]}/replace',201,admin,{'app':'Vervangen demosleutel','endpoint_access':{'*':{'*':True}}})
        check('Vervangen usersleutel werkt niet meer','GET','/warehouses',401,user)
        user = replacement['api_key']
        account['key'],account['key_id'] = user,replacement['id']
        save_secret('user',user)
        credential_path.write_text(json.dumps(credentials,indent=2)+'\n')
        credential_path.chmod(0o600)
        check('Nieuwe usersleutel werkt direct','GET','/warehouses',200,user)
        try:
            check('Admin verwijdert user via soft delete','DELETE',f'/accounts/{account["account_id"]}',204,admin)
            history = check('Account-ID en historie blijven bestaan','GET',f'/accounts/{account["account_id"]}',200,admin)
            assert history['id']==account['account_id'] and history['is_active'] is False
            check('Sleutel van verwijderd account werkt niet meer','GET','/warehouses',401,user)
            check('Opnieuw verwijderen geeft weer 204','DELETE',f'/accounts/{account["account_id"]}',204,admin)
        finally:
            require('PUT',f'/accounts/{account["account_id"]}',200,admin,{'name':account['name'],'email':account['email'],'role':'user','is_active':True})
            new_key = require('POST',f'/api_keys/{account["account_id"]}',201,admin,{'app':'Sprintdemo user na herstel','endpoint_access':{'*':{'*':True}}})
            account['key'],account['key_id'] = new_key['api_key'],new_key['id']
            save_secret('user',account['key'])
            credential_path.write_text(json.dumps(credentials,indent=2)+'\n')
            credential_path.chmod(0o600)
        check('Heractiveren maakt de oude sleutel niet geldig','GET','/warehouses',401,user)
        check('Nieuwe usersleutel staat klaar voor de presentatie','GET','/warehouses',200,account['key'])
    finally:
        args.results.parent.mkdir(parents=True,exist_ok=True)
        args.results.write_text(json.dumps({'datum':'2026-12-07','basis_url':base,'bron':'feature/fr-4-api-key-management','controles':results},indent=2,ensure_ascii=False)+'\n')
    print(f'Geslaagd: {len(results)} controles. Demoaccounts blijven klaarstaan; het tijdelijke artikel is verwijderd.')


if __name__=='__main__':main()
