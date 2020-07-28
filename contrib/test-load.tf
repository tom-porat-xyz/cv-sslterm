provider "aws" {
  version = "~> 2.70"
}
provider "template" {
  version = "~> 2.1"
}
provider "random" {
  version = "~> 2.3"
}

output "usage" {
  value = <<-EOF

    aws ssm send-command \
      --document-name ${aws_ssm_document.start_test.name} \
      --instance-ids ${join(" ", aws_instance.client[*].id)} \
      --parameters domainCount=10,connectCount=500,requestCount=1
  EOF
}
locals {
  ports = {
    HTTP  = 80
    HTTPS = 443
  }
  testid = random_id.test.hex
  prefix = "SslTerm-loadtest-${local.testid}"
  tags = {
    "sslterm-loadtest:testid" = local.testid
  }
  ubuntu18_ami_release = "20200716"
  ubuntu20_ami_release = "20200720"

  app_server_count     = 1
  sslterm_server_count = 1
  client_server_count  = 2
}

resource "random_id" "test" {
  byte_length = 4
}


# Use VPC defaults for running this test
#---------------------------------------
data "aws_vpc" "default" {
  default = true
}
data "aws_subnet_ids" "all" {
  vpc_id = data.aws_vpc.default.id
}
data "aws_security_group" "default" {
  vpc_id = data.aws_vpc.default.id
  name   = "default"
}

# Create and configure the machines for this test
#---------------------------------------------------
resource "aws_iam_instance_profile" "instance" {
  name = "${local.prefix}-instance"
  role = aws_iam_role.instance.name
}
resource "aws_iam_role" "instance" {
  name               = "${local.prefix}-instance"
  assume_role_policy = <<EOF
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Action": "sts:AssumeRole",
      "Principal": {
        "Service": "ec2.amazonaws.com"
      },
      "Effect": "Allow",
      "Sid": ""
    }
  ]
}
EOF
  tags               = local.tags
}
resource aws_iam_role_policy_attachment "instance_ssm" {
  role       = aws_iam_role.instance.name
  policy_arn = "arn:aws:iam::aws:policy/AmazonSSMManagedInstanceCore"
}
resource aws_iam_role_policy_attachment "instance_cloudwatch" {
  role       = aws_iam_role.instance.name
  policy_arn = "arn:aws:iam::aws:policy/CloudWatchAgentServerPolicy"
}
resource aws_iam_role_policy "instance_s3_read" {
  name = "${local.prefix}_s3_read"
  role = aws_iam_role.instance.name

  policy = <<-EOF
  {
    "Version": "2012-10-17",
    "Statement": [
      {
        "Sid": "ListObjectsInBucket",
        "Effect": "Allow",
        "Action": ["s3:ListBucket"],
        "Resource": ["${aws_s3_bucket.b.arn}"]
      },
      {
        "Sid": "AllObjectActions",
        "Effect": "Allow",
        "Action": "s3:GetObject",
        "Resource": ["${aws_s3_bucket.b.arn}/*"]
      }
    ]
  }
  EOF
}

resource "aws_security_group" "sslterm" {
  name        = "${local.prefix}-Sslterm"
  description = "Allow incoming http(s)"
  vpc_id      = data.aws_vpc.default.id

  ingress {
    description = "TLS from VPC"
    from_port   = 443
    to_port     = 443
    protocol    = "tcp"
    cidr_blocks = [data.aws_vpc.default.cidr_block]
  }
  ingress {
    description = "HTTP from VPC"
    from_port   = 80
    to_port     = 80
    protocol    = "tcp"
    cidr_blocks = [data.aws_vpc.default.cidr_block]
  }
  egress {
    from_port   = 0
    to_port     = 0
    protocol    = "-1"
    cidr_blocks = [data.aws_vpc.default.cidr_block]
  }
  tags = merge(
    {
      Name = "${local.prefix}-sslterm-group",
    },
    local.tags,
  )
}

data "aws_ami_ids" "ubuntu18" {
  owners = ["099720109477"]
  filter {
    name   = "name"
    values = ["ubuntu/images/hvm-ssd/ubuntu-bionic-18.04-amd64-server-${local.ubuntu18_ami_release}"]
  }
}
data "aws_ami_ids" "ubuntu20" {
  owners = ["099720109477"]
  filter {
    name   = "name"
    values = ["ubuntu/images/hvm-ssd/ubuntu-focal-20.04-amd64-server-${local.ubuntu20_ami_release}"]
  }
}
resource "aws_launch_template" "template" {
  name          = local.prefix
  instance_type = "t3.micro"
  tags          = local.tags

  image_id = data.aws_ami_ids.ubuntu20.ids[0]

  iam_instance_profile {
    arn = aws_iam_instance_profile.instance.arn
  }
  vpc_security_group_ids = [aws_security_group.sslterm.id, data.aws_security_group.default.id]

  tag_specifications {
    resource_type = "instance"
    tags = merge(
      local.tags,
      {
        "Name" = "${local.prefix}-instances-sslterm"
      }
    )
  }
  tag_specifications {
    resource_type = "volume"
    tags          = local.tags
  }
}
resource "aws_autoscaling_group" "sslterm" {
  name             = "${local.prefix}-instances-sslterm"
  max_size         = local.sslterm_server_count + 1
  min_size         = 0
  desired_capacity = local.sslterm_server_count

  vpc_zone_identifier = data.aws_subnet_ids.all.ids
  launch_template {
    id      = aws_launch_template.template.id
    version = "$Latest"
  }
}

resource "aws_s3_bucket" "b" {
  bucket_prefix = lower(local.prefix)
  tags          = local.tags

}
resource "aws_s3_bucket_object" "app_files" {
  for_each = toset([
    "../artifacts/SslTerm",
    "./create_test_certs.py",
    "./sslterm_configure_aws_ssm.py",
  ])
  bucket = aws_s3_bucket.b.id
  key    = basename(each.key)
  source = each.key
  etag   = filemd5(each.key)
}

data "aws_region" "current" {}

resource "aws_ssm_document" "setup_sslterm" {
  name = "${local.prefix}-setup-sslterm"
  tags = local.tags

  document_format = "YAML"
  document_type   = "Command"
  content         = <<DOC
schemaVersion: "2.2"
mainSteps:
  - action: aws:configurePackage
    name: install_cloudwatchagent
    inputs:
      name: AmazonCloudWatchAgent
      action: Install
  - action: aws:runShellScript
    name: configure_cloudwatchagent
    inputs:
      runCommand:
      - apt-get update
      - apt-get install -y --no-install-recommends collectd
      - apt-get install -y --no-install-recommends python3-pip
      - python3 -m pip install collectd-haproxy
      - echo 'LD_PRELOAD=/usr/lib/python3.8/config-3.8-x86_64-linux-gnu/libpython3.8.so' >> /etc/default/collectd
      - echo 'LoadPlugin "network"\n<Plugin network>\n<Server "127.0.0.1">\nSecurityLevel "Encrypt"\nUsername "user"\nPassword "pass"\n</Server>\n</Plugin>\nLoadPlugin "python"\n<Plugin python>\nImport "collectd_haproxy"\n<Module haproxy>\nSocket "/var/run/haproxy/admin.sock"\n</Module>\n</Plugin>\n' > /etc/collectd/collectd.conf
      - "echo 'user: pass' > /etc/collectd/auth_file"
      - systemctl restart collectd
      - amazon-cloudwatch-agent-ctl -a fetch-config -m ec2 -c ssm:${aws_ssm_parameter.sslterm_cloudwatch.name} -s
  - action: aws:downloadContent
    name: download_sslterm_binary
    inputs:
      destinationPath: /root/SslTerm
      sourceType: S3
      sourceInfo: "{ \"path\": \"https://${aws_s3_bucket.b.bucket_domain_name}/${aws_s3_bucket_object.app_files["../artifacts/SslTerm"].key}\" }"
  - action: aws:runShellScript
    name: install_sslterm
    inputs:
      runCommand:
      - /root/SslTerm install
  - action: aws:downloadContent
    name: download_sslterm_config_script
    inputs:
      destinationPath: /root/sslterm_configure_aws_ssm.py
      sourceType: S3
      sourceInfo: "{ \"path\": \"https://${aws_s3_bucket.b.bucket_domain_name}/${aws_s3_bucket_object.app_files["./sslterm_configure_aws_ssm.py"].key}\" }"
  - action: aws:runShellScript
    name: configure_sslterm
    inputs:
      runCommand:
      - echo "*** Installing boto3 ***"
      - apt-get install -y --no-install-recommends python3-boto3
      - echo "*** Running config script ***"
      - AWS_DEFAULT_REGION=${data.aws_region.current.name} /root/sslterm_configure_aws_ssm.py ${aws_ssm_parameter.sslterm.name}
  - action: aws:runShellScript
    name: start_sslterm
    inputs:
      runCommand:
      - systemctl start haproxy sslterm-sync-certs.timer
DOC
}
resource "aws_ssm_association" "sslterm" {
  name             = aws_ssm_document.setup_sslterm.name
  association_name = "${local.prefix}-setup-sslterm"
  targets {
    key    = "tag:aws:autoscaling:groupName"
    values = [aws_autoscaling_group.sslterm.name]
  }
}

# Replicate the production setup
#   by putting a NLB,between the client and SslTerm
#----------------------------------------------------
resource "aws_lb" "nlb" {
  name = lower(local.prefix)

  internal           = true
  load_balancer_type = "network"
  subnets            = data.aws_subnet_ids.all.ids

  tags = local.tags
}
resource "aws_lb_target_group" "sslterm" {
  for_each = local.ports

  name     = "${local.prefix}-${each.key}"
  port     = each.value
  protocol = "TCP"
  vpc_id   = data.aws_vpc.default.id

  health_check {
    protocol = each.key
    path     = "/aws-nlb-healthcheck"
  }
  stickiness {
    type    = "lb_cookie"
    enabled = false
  }

  # proxy_protocol_v2 = true
  # load_balancing_algorithm_type = "least_outstanding_requests"

  tags = local.tags
}
resource "aws_lb_listener" "sslterm" {
  for_each          = local.ports
  load_balancer_arn = aws_lb.nlb.arn
  port              = each.value
  protocol          = "TCP"

  default_action {
    type             = "forward"
    target_group_arn = aws_lb_target_group.sslterm[each.key].arn
  }
}

resource "aws_autoscaling_attachment" "sslterm" {
  for_each               = local.ports
  autoscaling_group_name = aws_autoscaling_group.sslterm.id
  alb_target_group_arn   = aws_lb_target_group.sslterm[each.key].arn
}

# Docker hosts
#------------------------------------------
resource "aws_instance" "client" {
  count = local.client_server_count

  ami                  = data.aws_ami_ids.ubuntu18.ids[0]
  iam_instance_profile = aws_iam_instance_profile.instance.id
  instance_type        = "t3.micro"

  tags = merge(
    local.tags,
    {
      "sslterm-loadtest:role" = "client",
      "Name"                  = "${local.prefix}-instances-client-${count.index + 1}"
    }
  )
}
resource "aws_ssm_parameter" "client_cloudwatch" {
  name = "/${local.prefix}/client-cloudwatch"
  description = "CloudWatch agent configuration"
  type = "String"
  value = jsonencode({
    logs = {
      logs_collected = {
        files = {
          collect_list = [
            {
              file_path = "/var/log/syslog",
              log_group_name = aws_cloudwatch_log_group.all.name, 
              log_stream_name = "client/syslog",
              timestamp_format = "%b %d %H %M %S",
            }
          ]
        }
      }
    }
  })
}
resource "aws_ssm_document" "setup_client" {
  name = "${local.prefix}-setup-client"
  tags = local.tags

  document_format = "YAML"
  document_type   = "Command"
  content         = <<-DOC
    schemaVersion: "2.2"
    mainSteps:
    - action: aws:configurePackage
      name: install_cloudwatchagent
      inputs:
        name: AmazonCloudWatchAgent
        action: Install
    - action: aws:runShellScript
      name: configure_cloudwatchagent
      inputs:
        runCommand:
        - amazon-cloudwatch-agent-ctl -a fetch-config -m ec2 -c ssm:${aws_ssm_parameter.client_cloudwatch.name} -s
    - action: aws:runShellScript
      name: install_docker
      inputs:
        runCommand:
        - apt-get update
        - apt-get install -y docker.io
        - docker --version
    - action: aws:runShellScript
      name: pull_slow_cooker_image
      inputs:
        runCommand:
        - docker pull docker.io/buoyantio/slow_cooker
    - action: aws:runShellScript
      name: connect_to_cifs_share
      inputs:
        runCommand:
        - apt-get install -y --no-install-recommends smbclient
        - echo "username=${local.smbuser}\npassword=${local.smbpass}\n" > /root/smbclient.conf
    DOC
}
resource "aws_ssm_document" "start_test" {
  name = "${local.prefix}-start-test"
  tags = local.tags

  document_format = "YAML"
  document_type   = "Command"
  content         = <<-DOC
    schemaVersion: "2.2"
    parameters:
      domainCount:
        description: "Number of unique HOSTs to use connect to during the test"
        type: String
        default: "10"
      connectCount:
        description: "Number of parallel connections during the test"
        type: String
        default: "100"
      requestCount:
        description: "Number of requests per seconds for EACH connection"
        type: String
        default: "2"
    mainSteps:
    - action: aws:runShellScript
      name: start_test
      inputs:
        runCommand:
        - smbclient -A /root/smbclient.conf ${local.smburl} -c 'get domains.txt /root/domains.txt'
        - printf "https://%s\n" $(head -n {{domainCount}} /root/domains.txt) > /root/urls.txt
        - printf "%s\t${aws_lb.nlb.dns_name}\t$(head -n {{domainCount}} /root/domains.txt | tr '\n' ' ')\n" $(dig +short ${aws_lb.nlb.dns_name}) > /root/hosts
        - docker run --name test-1 --restart=always --detach -v /root/urls.txt:/root/urls.txt:ro -v /root/hosts:/etc/hosts:ro buoyantio/slow_cooker -concurrency {{connectCount}} -qps {{requestCount}} @/root/urls.txt
        - docker run --name test-2 --restart=always --detach -v /root/urls.txt:/root/urls.txt:ro -v /root/hosts:/etc/hosts:ro buoyantio/slow_cooker -concurrency {{connectCount}} -qps {{requestCount}} @/root/urls.txt
  DOC
}
resource "aws_ssm_association" "client" {
  name             = aws_ssm_document.setup_client.name
  association_name = "${local.prefix}-setup-client"
  targets {
    key    = "tag:sslterm-loadtest:role"
    values = ["client"]
  }
  targets {
    key    = "tag:sslterm-loadtest:testid"
    values = [local.tags["sslterm-loadtest:testid"]]
  }
}

resource "aws_instance" "app" {
  count = local.app_server_count

  ami                  = data.aws_ami_ids.ubuntu18.ids[0]
  iam_instance_profile = aws_iam_instance_profile.instance.id
  instance_type        = "t3.micro"

  tags = merge(
    local.tags,
    {
      "sslterm-loadtest:role" = "app",
      "Name"                  = "${local.prefix}-instances-app-${count.index + 1}"
    }
  )
}
resource "aws_ssm_document" "setup_app" {
  name = "${local.prefix}-setup-app"
  tags = local.tags

  document_format = "YAML"
  document_type   = "Command"
  content         = <<-DOC
    schemaVersion: "2.2"
    mainSteps:
    - action: aws:runShellScript
      name: install_docker
      inputs:
        runCommand:
        - apt-get update
        - apt-get install -y docker.io
        - docker --version
    - action: aws:runShellScript
      name: start_app
      inputs:
        runCommand:
        - docker pull docker.io/library/nginx
        - docker run -d --name app -p 80:80 --restart=always docker.io/library/nginx
    DOC
}
resource "aws_ssm_association" "app" {
  name             = aws_ssm_document.setup_app.name
  association_name = "${local.prefix}-setup-app"
  targets {
    key    = "tag:sslterm-loadtest:role"
    values = ["app"]
  }
  targets {
    key    = "tag:sslterm-loadtest:testid"
    values = [local.tags["sslterm-loadtest:testid"]]
  }
}

resource "aws_instance" "share" {
  ami                  = data.aws_ami_ids.ubuntu18.ids[0]
  iam_instance_profile = aws_iam_instance_profile.instance.id
  instance_type        = "t3.nano"

  tags = merge(
    local.tags,
    {
      "sslterm-loadtest:role" = "share",
      "Name"                  = "${local.prefix}-instances-share"
    }
  )
}

locals {
  smbuser      = "user1"
  smbpass      = "pass1"
  smbsharename = "certs"
  smburl       = "//${aws_instance.share.private_ip}/${local.smbsharename}"
  app_servers  = formatlist("%s:80", aws_instance.app.*.private_ip)
}
resource "aws_ssm_parameter" "sslterm" {
  name        = "/${local.prefix}/sslterm"
  description = "JSON document to merge into options.json"
  type        = "String"
  value = jsonencode({
    "backend-servers" = local.app_servers,
    "cifs-domain"     = "WORKGROUP",
    "cifs-password"   = local.smbpass,
    "cifs-url"        = local.smburl,
    "cifs-user"       = local.smbuser,
    "cifs-version"    = "3.1.1"
  })
}
data "template_file" "sslterm_cloudwatch" {
  template = file("${path.module}/sslterm-cloudwatch-config.json")
  vars = {
    log_group         = aws_cloudwatch_log_group.all.name
    metrics_namespace = "${local.prefix}/SslTerm"
  }
}
resource "aws_ssm_parameter" "sslterm_cloudwatch" {
  name        = "/${local.prefix}/sslterm-cloudwatch"
  description = "CloudWatch agent configuration"
  type        = "String"
  value       = data.template_file.sslterm_cloudwatch.rendered
}


resource "aws_ssm_document" "setup_share" {
  name = "${local.prefix}-setup-share"
  tags = local.tags

  document_format = "YAML"
  document_type   = "Command"
  content         = <<-DOC
    schemaVersion: "2.2"
    mainSteps:
    - action: aws:runShellScript
      name: setup_samba_share
      inputs:
        runCommand:
        - apt-get update
        - apt-get install -y samba
        - mkdir /srv/certs
        - useradd ${local.smbuser} -M --shell /bin/false
        - echo "${local.smbpass}\n${local.smbpass}\n" | smbpasswd -s -a ${local.smbuser}
        - echo "[${local.smbsharename}]\n  path = /srv/certs\n  valid users = ${local.smbuser}" >> /etc/samba/smb.conf
        - systemctl restart smbd
    - action: aws:downloadContent
      name: download_create_test_certs_script
      inputs:
        destinationPath: /root/create_test_certs.py
        sourceType: S3
        sourceInfo: "{ \"path\": \"https://${aws_s3_bucket.b.bucket_domain_name}/${aws_s3_bucket_object.app_files["./create_test_certs.py"].key}\" }"
    - action: aws:runShellScript
      name: generate_test_certificates
      inputs:
        runCommand:
        - /root/create_test_certs.py -f --write-domains --count 50 /srv/certs
        - chmod -R +rX /srv/certs
    DOC
}
resource "aws_ssm_association" "share" {
  name             = aws_ssm_document.setup_share.name
  association_name = "${local.prefix}-setup-share"
  targets {
    key    = "tag:sslterm-loadtest:role"
    values = ["share"]
  }
  targets {
    key    = "tag:sslterm-loadtest:testid"
    values = [local.tags["sslterm-loadtest:testid"]]
  }
}


resource "aws_cloudwatch_log_group" "all" {
  name              = local.prefix
  tags              = local.tags
  retention_in_days = 3
}
