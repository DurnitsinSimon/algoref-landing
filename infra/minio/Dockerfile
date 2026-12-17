FROM alpine:3.23
RUN apk add --no-cache 'minio~0.20251015.172955' 'minio-client~0.20250813.083541' curl \
    && mkdir -p /data && chown minio:minio /data
COPY init.sh check.sh /opt/
RUN sed -i 's/\r$//' /opt/*.sh
USER minio
ENV HOME=/tmp
ENTRYPOINT ["minio"]
