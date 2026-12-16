# Creating a Windows Server 2025 Template on Proxmox VE for EazyHost

This guide walks through building a reusable **Windows Server 2025** KVM golden template on **Proxmox VE 8+** with **VirtIO drivers**, **QEMU Guest Agent**, and **Cloudbase-Init**, then registering it in EazyHost so admins and users can deploy VMs with automatic static IP, hostname, Administrator password, and disk expansion.

---

## Prerequisites

1. **Proxmox VE 8.2+** node with storage for VM disks (e.g. `local-lvm` or `ceph-pool`) and ISO images (`local`).
2. **Windows Server 2025 ISO** uploaded to `local:iso/SERVER_EVAL_x64FRE_en-us.iso` (or your licensed VL/MSDN ISO).
3. **VirtIO Drivers ISO** (`virtio-win.iso`) downloaded from Fedora:
   ```bash
   wget -O /var/lib/vz/template/iso/virtio-win.iso \
     https://fedorapeople.org/groups/virt/virtio-win/direct-downloads/stable-virtio/virtio-win.iso
   ```

---

## Step 1: Create the Base VM on Proxmox VE

Run the following on your Proxmox master node (replace `9011`, `local-lvm`, `vmbr0`, and the ISO filename to match your environment):

```bash
VMID=9011
STORAGE=local-lvm
BRIDGE=vmbr0
WIN_ISO="local:iso/SERVER_EVAL_x64FRE_en-us.iso"
VIRTIO_ISO="local:iso/virtio-win.iso"

qm create $VMID \
  --name "win2025-template" \
  --ostype win11 \
  --machine q35 \
  --bios ovmf \
  --cpu host \
  --cores 4 \
  --memory 4096 \
  --balloon 0 \
  --scsihw virtio-scsi-single \
  --scsi0 ${STORAGE}:45,discard=on,iothread=1,ssd=1 \
  --efidisk0 ${STORAGE}:1,efitype=4m,pre-enrolled-keys=1 \
  --tpmstate0 ${STORAGE}:1,version=v2.0 \
  --net0 virtio,bridge=${BRIDGE} \
  --ide0 ${WIN_ISO},media=cdrom \
  --ide1 ${VIRTIO_ISO},media=cdrom \
  --boot order=ide0\;scsi0 \
  --agent enabled=1 \
  --vga std
```

> **Tip:** EazyHost automatically preserves the template's configured `vga` adapter for templates with `OsFamily = Windows`, so you can choose `std`, `virtio`, or `qxl` here and it won't be overwritten on deploy.

Start the VM and open its Proxmox **noVNC Console**:

```bash
qm start $VMID
```

---

## Step 2: Install Windows Server 2025 with VirtIO Drivers

1. Press any key at the `Press any key to boot from CD or DVD...` prompt.
2. Select **Windows Server 2025 Standard (Desktop Experience)** (or Datacenter / Core).
3. At the disk selection screen, no disk will appear yet because it uses `virtio-scsi-single`:
   - Click **Load Driver** → **Browse**.
   - Select `virtio-win` CD → `vioscsi\2k25\amd64` (fall back to `2k22\amd64` if `2k25` is not in your ISO).
   - Install **Red Hat VirtIO SCSI pass-through controller**.
4. Optionally load the network driver now (`NetKVM\2k25\amd64`) or install all VirtIO drivers after first login.
5. Select the 45 GB unallocated disk and complete Windows Setup.
6. Set a temporary Administrator password and sign in.

---

## Step 3: Install VirtIO Guest Tools, QEMU Guest Agent & Enable RDP

Inside Windows Server 2025:

1. Open the **virtio-win** CD drive and run **`virtio-win-guest-tools.exe`** (installs VirtIO network, balloon, serial, and **QEMU Guest Agent**).
2. Open an elevated **PowerShell** window and enable RDP + ping + clean Windows settings:

```powershell
# Enable Remote Desktop & Firewall rule
Set-ItemProperty -Path 'HKLM:\System\CurrentControlSet\Control\Terminal Server' -Name "fDenyTSConnections" -Value 0
Enable-NetFirewallRule -DisplayGroup "Remote Desktop"

# Optional: allow ICMP ping for monitoring
Enable-NetFirewallRule -DisplayName "File and Printer Sharing (Echo Request - ICMPv4-In)"

# Verify QEMU Guest Agent service is running
Get-Service QEMU-GA
```

3. Install the latest Windows Updates and reboot if needed.

---

## Step 4: Install & Configure Cloudbase-Init (for Proxmox Cloud-Init)

EazyHost configures Proxmox VMs via Proxmox's Cloud-Init drive (`ciuser`, `cipassword`, `ipconfig0`, hostname) and resizes the disk (`qm resize`). **Cloudbase-Init** reads that drive on first boot and applies hostname, static IP, Administrator password, and expands `C:\`.

1. Download and run the **Cloudbase-Init (64-bit MSI)** installer from:
   `https://cloudbase.it/cloudbase-init/#download`
2. During the wizard:
   - **Username**: `Administrator`
   - **Network adapter**: leave default (or select the Red Hat VirtIO Ethernet Adapter)
   - **Serial port for logging**: `COM1` (or none)
   - **Uncheck** *"Run Cloudbase-Init service as LocalSystem"* only if you have a specific reason; otherwise **keep it checked**.
   - On the final screen, **DO NOT check "Run Sysprep"** yet — click **Finish** first so we can tune the config.
3. Edit `C:\Program Files\Cloudbase Solutions\Cloudbase-Init\conf\cloudbase-init.conf` (as Administrator):

```ini
[DEFAULT]
username=Administrator
groups=Administrators
inject_user_password=true
first_logon_behaviour=no
config_drive_raw_hhd=true
config_drive_cdrom=true
config_drive_vfat=true
bsdtar_path=C:\Program Files\Cloudbase Solutions\Cloudbase-Init\bin\bsdtar.exe
mtools_path=C:\Program Files\Cloudbase Solutions\Cloudbase-Init\bin\
verbose=true
debug=true
logdir=C:\Program Files\Cloudbase Solutions\Cloudbase-Init\log\
logfile=cloudbase-init.log
default_log_levels=comtypes=INFO,suds=INFO,iso8601=WARN,requests=WARN
logging_serial_port_settings=
mtu_use_dhcp_config=true
ntp_use_dhcp_config=true
local_scripts_path=C:\Program Files\Cloudbase Solutions\Cloudbase-Init\LocalScripts\
metadata_services=cloudbaseinit.metadata.services.configdrive.ConfigDriveService
plugins=cloudbaseinit.plugins.common.mtu.MTUPlugin,cloudbaseinit.plugins.windows.ntpclient.NTPClientPlugin,cloudbaseinit.plugins.common.sethostname.SetHostNamePlugin,cloudbaseinit.plugins.windows.createuser.CreateUserPlugin,cloudbaseinit.plugins.windows.setuserpassword.SetUserPasswordPlugin,cloudbaseinit.plugins.common.networkconfig.NetworkConfigPlugin,cloudbaseinit.plugins.windows.extendvolumes.ExtendVolumesPlugin,cloudbaseinit.plugins.common.localscripts.LocalScriptsPlugin
```

> **Key settings:**
> - `first_logon_behaviour=no` prevents Windows from forcing a password change on first RDP login.
> - `ExtendVolumesPlugin` automatically expands the `C:\` partition to match the VM plan's disk size resized by EazyHost.
> - `ConfigDriveService` reads Proxmox's `ide2: <storage>:cloudinit` drive (`ipconfig0`, `ciuser`, `cipassword`).

---

## Step 5: Generalize with Sysprep & Shut Down

Run Sysprep from an elevated **PowerShell** window using Cloudbase-Init's `Unattend.xml`:

```powershell
cd "C:\Program Files\Cloudbase Solutions\Cloudbase-Init\conf"
C:\Windows\System32\Sysprep\Sysprep.exe /generalize /oobe /shutdown /unattend:Unattend.xml
```

Wait until the VM powers off completely in Proxmox.

---

## Step 6: Detach ISOs, Attach Cloud-Init Drive, and Convert to Template

On the Proxmox host shell:

```bash
VMID=9011
STORAGE=local-lvm

# Remove Windows and VirtIO installer CD-ROMs
qm set $VMID --delete ide0
qm set $VMID --delete ide1

# Attach Proxmox Cloud-Init drive for Cloudbase-Init
qm set $VMID --ide2 ${STORAGE}:cloudinit

# Set boot order to SCSI disk only
qm set $VMID --boot order=scsi0

# Convert VM to a reusable template
qm template $VMID
```

---

## Step 7: Register the Template in EazyHost

### Option A: Admin Web UI (`/Templates`)
1. Sign in as an Admin and open **Templates** (`/Templates`).
2. Click **Add Template**.
3. Select **OS Family: Windows** (this auto-fills `Cloudbase-Init`, `Administrator`, and `2 vCPU / 4096 MB / 50 GB` minimums).
4. Fill in:
   - **Cluster**: your Proxmox VE cluster
   - **Template name**: `Windows Server 2025`
   - **Slug**: `windows-2025`
   - **OS Version**: `2025`
   - **Edition**: `Standard (Desktop Experience)`
   - **Proxmox VMID**: `9011`
   - **Default user**: `Administrator`
   - **Min vCPU / Min RAM / Min Disk**: `2` / `4096` / `50`
   - **License surcharge ($/mo)**: `0` (or your Windows license monthly add-on)
5. Click **Add Template**.
6. If your Proxmox cluster has multiple nodes, click **Sync Nodes** so EazyHost replicates template `9011` across nodes.

### Option B: Admin REST API (`POST /api/admin/templates`)
```http
POST /api/admin/templates
Authorization: Bearer <ADMIN_JWT>
Content-Type: application/json

{
  "proxmoxClusterId": "<CLUSTER_GUID>",
  "name": "Windows Server 2025",
  "slug": "windows-2025",
  "description": "Windows Server 2025 with VirtIO & Cloudbase-Init",
  "proxmoxTemplateVmId": 9011,
  "defaultUsername": "Administrator",
  "iconKey": "windows",
  "osFamily": 1,
  "osVersion": "2025",
  "edition": "Standard (Desktop Experience)",
  "provisioningMethod": 1,
  "minCpuCores": 2,
  "minMemoryMb": 4096,
  "minDiskGb": 50,
  "licenseMonthlyPrice": 0,
  "isActive": true
}
```

To update or disable the template later via API:
- **Update**: `PUT /api/admin/templates/{id}`
- **Disable / Enable**: `PATCH /api/admin/templates/{id}/status` with `{ "isActive": false }` (or `{ "isActive": true }`).
