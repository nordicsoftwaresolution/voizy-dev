#Docker
docker ps
docker compose exec app python azure-di.py
docker compose exec app bash
docker compose exec nginx bash
docker compose up -d --build 
docker compose logs -f

#Loggar 
docker compose logs -f
docker compose logs -f app
docker compose logs -f nginx
docker logs a7bda5c99ad6  --tail 100 #app container
docker logs 19ae83946da1 --tail 100 #nginx container


systemctl status

#Development
docker compose exec app sh -lc 'tail -f /app/logs/log-$(date +%d-%m-%Y).txt'

#General server settings
timedatectl status
sudo timedatectl set-timezone Europe/Stockholm


#Till server
scp -r "C:\Users\Vilhe\1. Development\server\voizy-v2-server\*" root@46.62.232.48:/opt/



#Från server


root@voizy-v2:/# = root-katalogen, högst upp i hela filsystemet. Allt ligger under den.
root@voizy-v2:~# = root-användaren, superadmin i Linux.
