#!/usr/bin/env python3
"""
Companion script for running SslTerm on AWS EC2.

After `SslTerm install` ran sucesfully on the instance, this script will configure it.

It will pull the configuration from SSM parameter store, and apply it to the local options JSON file.
"""
import argparse
import json

import boto3


OPTIONS_JSON = '/opt/sslterm/options.json'


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('parameter_name', help='Name of an SSM Parameter name, containing JSON string')
    args = ap.parse_args()

    print('Applying configuration for SslTerm')

    param_name = args.parameter_name
    print('reading from SSM Parameter Store: {!r}'.format(param_name))
    new_options = read_from_ssm_parameter_store(param_name)

    print('merging new config with existing options file @ {!r}'.format(OPTIONS_JSON))
    update_options_json(OPTIONS_JSON, **new_options)

    print('Done - applied {} config options'.format(len(new_options)))


def read_from_ssm_parameter_store(param_name):
    ssm_client = boto3.client('ssm')
    param_result = ssm_client.get_parameter(Name=param_name)
    param_value = json.loads(param_result['Parameter']['Value']) # expecting the value to be valid JSON string
    return param_value


def update_options_json(path, **newopts):
    with open(path) as f:
        options = json.load(f)

    for (k,v) in newopts.items():
        if k not in options:
            # ensure the parameter name is correct - by checking if it exists in options.json
            # SslTerm generates a file with all KNOWN options.
            raise Exception('invalid option, {!r} does not exist in file: {!r}'.format(k, path))
        options[k] = v

    with open(path, 'w') as f:
        json.dump(options, f, indent=4, sort_keys=True, separators=(', ', ': '))


if __name__ == '__main__':
    main()

