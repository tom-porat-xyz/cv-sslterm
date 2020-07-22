#!/usr/bin/env python3
"""
Generates SSL certificates for testing.

On every run it creates a new CA, with an intermediate, uses it to sign a number of domains.
It generates pfx (pkcs12) files, but it can also retain the original PEM files.

It requires the host system to have `openssl` installed.

NOTE: running the on a clean version is was not tested,
      and most likely will have issues,
      being able to run this script inside a Docker container will be a sure sign this comment is no longer relevant.
"""
import argparse
import collections
import os
import shutil
import subprocess
import tempfile


_SslParams = collections.namedtuple('SslParams', ['rsa_keysize', 'days_valid'])
CA     = _SslParams(4086, 3650)
SUB_CA = _SslParams(4086, 730)
SERVER = _SslParams(2048, 90)


def fmt_domain_name(x):
    return 'testhost-{}.example.com'.format(x)


def fmt_subject(common_name):
    return '/C=US/L=ABC/O=Test/CN={}/'.format(common_name)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('-c', '--count', type=int, default=15, help='number of certificates to create')
    ap.add_argument('-f', '--force', action='store_true', help='delete output dir if it exists')
    ap.add_argument('--write-domains', action='store_true', help='output a text file with domain names alongside the certificates')
    ap.add_argument('--pem', action='store_true', help='create PEM certificates')
    ap.add_argument('--pfx', action='store_true', help='create PFX certificates')
    ap.add_argument('output_dir', help='directory where new certificates will be saved')
    args = ap.parse_args()

    # by default - generate pfx files and delete the PEMs
    if not (args.pem and args.pfx):
        args.pem = False
        args.pfx = True

    if os.path.exists(args.output_dir):
        if args.force:
            shutil.rmtree(args.output_dir)
        else:
            raise Exception('Output directory {!r} exists, run with \'-f\' to overwrite it')

    # for filenames - pad it for sorting
    zfill_width = len(str(args.count))

    # no partial writes - work inside a temp directory and copy data out in the end
    with tempfile.TemporaryDirectory() as tmpdir:
        gen = OpensslGen(tmpdir)
        print('creating CA files')

        # for more real-world test - create an intermediate CA and use it to sign the server certs
        ca = gen.create_pems('ca-certs/CA', 'CA for testing', CA)
        sub_ca = gen.create_pems('ca-certs/SUB-CA', 'Intermediary CA for testing', SUB_CA, ca)

        domains = [
                fmt_domain_name(str(n + 1).zfill(zfill_width))
                for n
                in range(args.count)
        ]
        for domain in domains:
            print('creating cert for {!r}'.format(domain))
            server_cert = gen.create_pems(domain, domain, SERVER, sub_ca)
            if args.pfx:
                gen.convert_to_pfx(server_cert, [sub_ca.certificate], delete_pemfiles=(not args.pem))

        if args.write_domains:
            url_file_path = os.path.join(tmpdir, 'domains.txt')
            with open(url_file_path, 'w') as url_file:
                url_file.writelines(map('{}\n'.format, domains))

        shutil.copytree(tmpdir, args.output_dir)


def _openssl(*args):
    return subprocess.check_output(['openssl', *args], stderr=subprocess.STDOUT)


PemFiles = collections.namedtuple('PemFiles', ['certificate', 'csr', 'key'])


class OpensslGen:
    """ Runs `openssl` commands inside a directory
    """
    def __init__(self, dirpath):
        self._dir = dirpath

    def create_pems(self, filename, common_name, sslparams, ca_pemfiles=None):
        # make the filename relative to the directory that `self` operates on,
        # calling `os.makedirs` enables passing nested paths such as: `/my/folder/file.txt`.
        path = os.path.abspath(os.path.join(self._dir, filename))
        os.makedirs(os.path.dirname(path), exist_ok=True)

        pemfiles = PemFiles(
                certificate = path + '.crt',
                csr         = path + '.csr',
                key         = path + '.key',
        )
        subject = fmt_subject(common_name)

        # create a key for the new certificate
        _openssl('genrsa', '-out', pemfiles.key, str(sslparams.rsa_keysize))
        # create a CSR signed with the new key
        _openssl('req', '-new', '-sha256', '-subj', subject, '-key', pemfiles.key, '-out', pemfiles.csr)

        # sign the CSR, either as self signed, or by a CA
        sign_args = [
                'x509', '-req', '-in', pemfiles.csr,
                '-out', pemfiles.certificate,
                '-days', str(sslparams.days_valid),
        ]
        if ca_pemfiles:
            sign_args += [ '-CA', ca_pemfiles.certificate, '-CAkey', ca_pemfiles.key, '-CAcreateserial' ]
        else:
            sign_args += [ '-signkey', pemfiles.key ]
        _openssl(*sign_args)

        return pemfiles

    def convert_to_pfx(self, pemfiles, intermediate_certs=[], delete_pemfiles=True):
        path = os.path.splitext(pemfiles.certificate)[0] + '.pfx'
        convert_args = [
                'pkcs12', '-export', '-nodes', '-passout', 'pass:',
                '-out', path,
                '-inkey', pemfiles.key,
                '-in', pemfiles.certificate,
        ]
        for crt in intermediate_certs:
            convert_args += ['-certfile', crt]

        _openssl(*convert_args)

        if delete_pemfiles:
            [ os.unlink(pemfile) for pemfile in pemfiles ]


if __name__ == '__main__':
    main()

