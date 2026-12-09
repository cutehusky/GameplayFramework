FROM ubuntu:24.04
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates libatomic1 libstdc++6 && rm -rf /var/lib/apt/lists/*
WORKDIR /game
ENV HOME=/tmp
COPY . .
RUN chmod +x GameplayFramework.x86_64
USER 65532:65532
EXPOSE 7777/udp
ENTRYPOINT ["/bin/sh", "-c", "rm -f /tmp/gameplay-ready && exec ./GameplayFramework.x86_64 -batchmode -nographics -logFile - -port 7777"]
