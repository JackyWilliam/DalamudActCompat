#Requires -Version 7.4

# Downloads for the release checks. PowerShell waits forever by default, so a connection that
# dropped half way once held a release for an hour. These give up after a while and try again.
# Use it with: . (Join-Path $PSScriptRoot "network-retry.ps1")

function Invoke-WithNetworkRetry {
    param(
        # Receives the time limits as a hashtable to splat onto the web cmdlet.
        [Parameter(Mandatory = $true)]
        [scriptblock] $Request,

        [Parameter(Mandatory = $true)]
        [string] $Uri,

        # Counts silence, not the whole download: a slow file that keeps arriving is left alone.
        [int] $SilenceSeconds = 60,

        [int] $Attempts = 3,

        [int] $PauseSeconds = 5
    )

    $limits = @{
        ConnectionTimeoutSeconds = $SilenceSeconds
        OperationTimeoutSeconds = $SilenceSeconds
    }

    for ($attempt = 1; $attempt -le $Attempts; $attempt++) {
        try {
            return & $Request $limits
        } catch {
            $reason = $_.Exception.Message

            # The server did answer. Only "busy" and "broken right now" can change on a second try.
            $status = [int] $_.Exception.Response.StatusCode
            $isFinalAnswer = $status -ge 400 -and $status -lt 500 -and $status -notin 408, 429

            if ($isFinalAnswer -or $attempt -eq $Attempts) {
                throw "Could not download $Uri (attempt $attempt of $Attempts): $reason"
            }

            Write-Host "Download attempt $attempt of $Attempts failed, trying again: $Uri ($reason)"
            Start-Sleep -Seconds $PauseSeconds
        }
    }
}

function Save-RemoteFile {
    param(
        [Parameter(Mandatory = $true)]
        [string] $Uri,

        [Parameter(Mandatory = $true)]
        [string] $OutFile,

        [hashtable] $Headers = @{}
    )

    # Each attempt starts the file over, so a half-finished one is never kept.
    Invoke-WithNetworkRetry -Uri $Uri -Request {
        param($limits)
        Invoke-WebRequest -Uri $Uri -OutFile $OutFile -Headers $Headers @limits
    }
}

function Get-RemoteJson {
    param(
        [Parameter(Mandatory = $true)]
        [string] $Uri,

        [hashtable] $Headers = @{}
    )

    Invoke-WithNetworkRetry -Uri $Uri -Request {
        param($limits)
        Invoke-RestMethod -Uri $Uri -Headers $Headers @limits
    }
}
