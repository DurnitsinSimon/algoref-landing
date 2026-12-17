#!/bin/sh
set -eu

mcli alias set storage "$Storage__Endpoint" "$MINIO_ROOT_USER" "$MINIO_ROOT_PASSWORD" >/dev/null
mcli mb --ignore-existing "storage/$Storage__Bucket"
mcli anonymous set none "storage/$Storage__Bucket"

cat > /tmp/images-policy.json <<EOF
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Effect": "Allow",
      "Action": ["s3:GetBucketLocation"],
      "Resource": ["arn:aws:s3:::$Storage__Bucket"]
    },
    {
      "Effect": "Allow",
      "Action": ["s3:GetObject", "s3:PutObject", "s3:DeleteObject"],
      "Resource": ["arn:aws:s3:::$Storage__Bucket/*"]
    }
  ]
}
EOF
mcli admin policy create storage landing-image-objects /tmp/images-policy.json
mcli admin user add storage "$Storage__AccessKey" "$Storage__SecretKey"
mcli admin policy attach storage landing-image-objects --user "$Storage__AccessKey"
