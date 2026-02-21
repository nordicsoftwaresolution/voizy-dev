#Docker
docker ps
docker compose exec app python azure-di.py
docker compose exec app bash
docker compose exec nginx bash
docker compose up -d --build
docker compose restart nginx
docker compose logs -f

#Loggar 
docker compose logs -f
docker compose logs -f app
docker compose logs -f nginx
docker logs a4f62f65de04  --tail 100 #app container
docker logs 59d52f2f908d --tail 100 #nginx container
tail -f log.log
docker compose exec app sh -c "tail -f /app/tmp/log.log"
find . -maxdepth 1 ! -name 'log.log' ! -name '.' -exec rm -f {} +

systemctl status

#Development
docker compose exec app sh -c "tail -f /app/tmp/log.log"

#General server settings
timedatectl status
sudo timedatectl set-timezone Europe/Stockholm


#Till server
scp -r "C:\Users\Vilhe\1. Development\6. Desktop Appar\Voizy\voizy-v2-server\*" root@46.62.232.48:/opt/


#Från server
ssh root@46.62.232.48 "cd /opt && docker compose exec -T app tar -C /app/tmp -cf - ." | tar -xf - -C "C:\Users\Vilhe\1. Development\6. Desktop Appar\Voizy\voizy-v2-server\app\tmp"



#Kom i håg
root@voizy-v2:/# = root-katalogen, högst upp i hela filsystemet. Allt ligger under den.
root@voizy-v2:~# = root-användaren, superadmin i Linux.
