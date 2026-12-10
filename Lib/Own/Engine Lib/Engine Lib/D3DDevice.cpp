// D3DDevice.cpp: implementation of the CD3DDevice class.
//
//////////////////////////////////////////////////////////////////////

#include "stdafx.h"

// The render layer's current device (TRenderDevice.h), whichever backend made it.
CTRenderDevice *CTRenderDevice::m_pCURRENT = NULL;

DWORD CD3DDevice::m_dwPolyCount = 0;
DWORD CD3DDevice::m_dwWorldAniso = 0;
D3DTEXTUREFILTERTYPE CD3DDevice::m_WorldMinFilter = D3DTEXF_LINEAR;

// Item 4: color controls. 1.0 = identity / no visual change (defaults). Tune these (or wire
// to the options UI) to brighten/grade the image.
FLOAT CD3DDevice::m_fAmbientScale = 1.0f;
FLOAT CD3DDevice::m_fBrightness   = 1.0f;
FLOAT CD3DDevice::m_fContrast     = 1.0f;
FLOAT CD3DDevice::m_fGamma        = 1.0f;

// Scale only the RGB channels of an ambient color by m_fAmbientScale, preserving alpha and
// clamping to 255. With the default scale of 1.0 the color is returned unchanged.
DWORD CD3DDevice::ScaleAmbient( DWORD dwAmbient)
{
	if( m_fAmbientScale == 1.0f )
		return dwAmbient;

	DWORD a = (dwAmbient >> 24) & 0xFF;
	DWORD r = (dwAmbient >> 16) & 0xFF;
	DWORD g = (dwAmbient >>  8) & 0xFF;
	DWORD b =  dwAmbient        & 0xFF;

	r = (DWORD) min( 255.0f, r * m_fAmbientScale);
	g = (DWORD) min( 255.0f, g * m_fAmbientScale);
	b = (DWORD) min( 255.0f, b * m_fAmbientScale);

	return (a << 24) | (r << 16) | (g << 8) | b;
}

//////////////////////////////////////////////////////////////////////
// Construction/Destruction
//////////////////////////////////////////////////////////////////////

CD3DDevice::CD3DDevice()
{
	ZeroMemory( &m_vPRESENT, sizeof(m_vPRESENT));

	for( int i=0; i<VS_COUNT; i++)
		m_pDECL[i] = NULL;

	m_pBACKTEX = NULL;
	m_pBACKTEX2 = NULL;
	m_pBACKBUF = NULL;
	m_pBACKBUF2 = NULL;
	m_pRTARGET = NULL;
	m_pBACKVB = NULL;
	m_pZBUF = NULL;

	m_bRESET = FALSE;

	m_pMainWnd = NULL;
	m_pDevice = NULL;

	m_lVIDEOMEM = 0;
	m_lSYSMEM = 0;

	ZeroMemory( &m_vCAPS, sizeof(D3DCAPS9));
}

CD3DDevice::~CD3DDevice()
{
	ReleaseDevice();
}

void CD3DDevice::SetResetFlag( BYTE bRESET)
{
	SMART_LOCKCS(&m_cs);
	m_bRESET = bRESET;
}

BYTE CD3DDevice::GetResetFlag()
{
	SMART_LOCKCS(&m_cs);
	return m_bRESET;
}

BOOL CD3DDevice::GetDesktopMode( D3DDISPLAYMODE *pMODE)
{
	CSize vSCREEN = CTWindow::GetScreenSize();

	if( !vSCREEN.cx || !vSCREEN.cy )
		return FALSE;

	pMODE->Width = UINT(vSCREEN.cx);
	pMODE->Height = UINT(vSCREEN.cy);
	pMODE->RefreshRate = 0;
	pMODE->Format = D3DFMT_X8R8G8B8;

	return TRUE;
}

void CD3DDevice::GetDisplayModes( D3DFORMAT nFormat, std::vector<D3DDISPLAYMODE>& vMODES)
{
	vMODES.clear();

	std::vector<CSize> vSIZE;
	CTWindow::GetDisplayModes(vSIZE);

	for( size_t i=0; i<vSIZE.size(); i++)
	{
		D3DDISPLAYMODE vMODE = { UINT(vSIZE[i].cx), UINT(vSIZE[i].cy), 0, nFormat };
		vMODES.push_back(vMODE);
	}
}

// The caps the engine reads, as a current Direct3D 9 card reports them (bgfx draws on such cards).
void CD3DDevice::GetDefaultCaps( D3DCAPS9 *pCaps)
{
	ZeroMemory( pCaps, sizeof(D3DCAPS9));

	pCaps->DeviceType = D3DDEVTYPE_HAL;
	pCaps->Caps2 = 0xE0020000;
	pCaps->Caps3 = 0x000003A0;
	pCaps->DevCaps = 0x001BBEF0;
	pCaps->PrimitiveMiscCaps = 0x002FCEF2;
	pCaps->RasterCaps = 0x07732191;
	pCaps->MaxAnisotropy = 16;
	pCaps->MaxPrimitiveCount = 0x00FFFFFF;
	pCaps->MaxVertexIndex = 0x00FFFFFF;
	pCaps->VertexShaderVersion = 0xFFFE0300;
	pCaps->PixelShaderVersion = 0xFFFF0300;
}

D3DFORMAT CD3DDevice::GetBestZFormat( UINT nAdapter,
									  D3DDEVTYPE nType,
									  D3DFORMAT nFormat)
{
	return D3DFMT_D24S8;
}

void CD3DDevice::InitBACK( D3DDISPLAYMODE *pMODE)
{
	static PVERTEX vMESH[] = {
		{ -0.5f, 0.0f,  0.5f, 0.0f, 0.0f},
		{  0.5f, 0.0f,  0.5f, 1.0f, 0.0f},
		{ -0.5f, 0.0f, -0.5f, 0.0f, 1.0f},
		{  0.5f, 0.0f, -0.5f, 1.0f, 1.0f}};
	LPVOID pDATA = NULL;

	m_pDevice->CreateVertexBuffer(
		4 * sizeof(PVERTEX),
		0, T3DFVF_PVERTEX,
		D3DPOOL_MANAGED,
		&m_pBACKVB, NULL);

	D3DXCreateTexture(
		m_pDevice,
		pMODE->Width,
		pMODE->Height, 1,
		D3DUSAGE_RENDERTARGET,
		pMODE->Format,
		D3DPOOL_DEFAULT,
		&m_pBACKTEX);

	m_pBACKTEX->GetSurfaceLevel( 0, &m_pBACKBUF);
	m_pDevice->GetDepthStencilSurface(&m_pZBUF);
	m_pDevice->GetRenderTarget( 0, &m_pRTARGET);

	m_pBACKVB->Lock( 0, 0, &pDATA, 0);
	memcpy( pDATA, vMESH, 4 * sizeof(PVERTEX));
	m_pBACKVB->Unlock();
}

void CD3DDevice::ReleaseBACK()
{
	if(m_pBACKBUF)
	{
		m_pBACKBUF->Release();
		m_pBACKBUF = NULL;
	}

	if(m_pBACKBUF2)
	{
		m_pBACKBUF2->Release();
		m_pBACKBUF2 = NULL;
	}

	if(m_pRTARGET)
	{
		m_pRTARGET->Release();
		m_pRTARGET = NULL;
	}

	if(m_pZBUF)
	{
		m_pZBUF->Release();
		m_pZBUF = NULL;
	}

	if(m_pBACKTEX)
	{
		m_pBACKTEX->Release();
		m_pBACKTEX = NULL;
	}

	if(m_pBACKTEX2)
	{
		m_pBACKTEX2->Release();
		m_pBACKTEX2 = NULL;
	}

	if(m_pBACKVB)
	{
		m_pBACKVB->Release();
		m_pBACKVB = NULL;
	}
}

BOOL CD3DDevice::InitDevices( CTWindow *pWnd)
{
	if( !pWnd || !TSAFE_HWND(pWnd) )
		return FALSE;

	D3DDISPLAYMODE d3ddm;
	if(!GetDesktopMode(&d3ddm))
		return FALSE;

	if(!m_option.m_bWindowedMode)
		d3ddm.Format = D3DFMT_X8R8G8B8;

	std::vector<D3DDISPLAYMODE> vMODES;
	GetDisplayModes( d3ddm.Format, vMODES);

	UINT uLastDeltaX = 0xFFFFFFFF;
	UINT uLastDeltaY = 0xFFFFFFFF;
	D3DDISPLAYMODE LastMode = d3ddm;

	for( size_t i=0 ; i < vMODES.size() ; ++i )
	{
		D3DDISPLAYMODE& mode = vMODES[i];

		if( d3ddm.Format == mode.Format && d3ddm.RefreshRate == mode.RefreshRate )
		{
			UINT uDeltaX = abs( (int)((mode.Width) - (m_option.m_dwScreenX)) );
			UINT uDeltaY = abs( (int)((mode.Height) - (m_option.m_dwScreenY)) );

			if( uDeltaX <= uLastDeltaX && uDeltaY <= uLastDeltaY )
			{
				LastMode = mode;

				uLastDeltaX = uDeltaX;
				uLastDeltaY = uDeltaY;
			}
		}
	}

	m_option.m_dwScreenX = LastMode.Width;
	m_option.m_dwScreenY = LastMode.Height;

	CD3DImage::m_dwScreenX = d3ddm.Width = m_option.m_dwScreenX;
	CD3DImage::m_dwScreenY = d3ddm.Height = m_option.m_dwScreenY;
	ZeroMemory( &m_vPRESENT, sizeof(m_vPRESENT));

	m_vPRESENT.PresentationInterval = m_option.m_dwPresentationInterval;
	m_vPRESENT.SwapEffect = D3DSWAPEFFECT_COPY;

	m_vPRESENT.Windowed = m_option.m_bWindowedMode;
	m_vPRESENT.BackBufferWidth = d3ddm.Width;
	m_vPRESENT.BackBufferHeight = d3ddm.Height;
	m_vPRESENT.BackBufferFormat = d3ddm.Format;

	m_vPRESENT.FullScreen_RefreshRateInHz = D3DPRESENT_RATE_DEFAULT;

	if(!m_vPRESENT.Windowed)
		m_vPRESENT.FullScreen_RefreshRateInHz = d3ddm.RefreshRate;

	m_vPRESENT.AutoDepthStencilFormat = GetBestZFormat(
		D3DADAPTER_DEFAULT,
		D3DDEVTYPE_HAL,
		d3ddm.Format);

	m_vPRESENT.EnableAutoDepthStencil = TRUE;
	GetDefaultCaps(&m_vCAPS);

	if (m_vCAPS.Caps3 & D3DCAPS3_ALPHA_FULLSCREEN_FLIP_OR_DISCARD && m_vCAPS.DevCaps & D3DDEVCAPS_EXECUTEVIDEOMEMORY)
		m_vPRESENT.SwapEffect = D3DSWAPEFFECT_DISCARD;

	m_pDevice = CreateRenderDeviceBGFX( TSAFE_HWND(pWnd), &m_vPRESENT, &m_vCAPS);
	if(!m_pDevice)
		return FALSE;

	InitCAPS();
	InitAnisoCaps();
	ApplyGammaRamp();

	if( m_option.m_nTextureDetail == TEXTURE_DETAIL_COUNT )
		if( m_lSYSMEM < 1000000000 )
			m_option.m_nTextureDetail = TEXTURE_DETAIL_LOW;
		else if( m_lSYSMEM < 2000000000 || m_lVIDEOMEM < 256 )
			m_option.m_nTextureDetail = TEXTURE_DETAIL_MED;
		else
			m_option.m_nTextureDetail = TEXTURE_DETAIL_HI;

	D3DVERTEXELEMENT9 vWMESHDECL[] = {
		{ 0, 0, D3DDECLTYPE_FLOAT3, D3DDECLMETHOD_DEFAULT, D3DDECLUSAGE_POSITION, 0},
		{ 0, 12, D3DDECLTYPE_FLOAT3, D3DDECLMETHOD_DEFAULT, D3DDECLUSAGE_BLENDWEIGHT, 0},
		{ 0, 24, D3DDECLTYPE_D3DCOLOR, D3DDECLMETHOD_DEFAULT, D3DDECLUSAGE_BLENDINDICES, 0},
		{ 0, 28, D3DDECLTYPE_FLOAT3, D3DDECLMETHOD_DEFAULT, D3DDECLUSAGE_NORMAL, 0},
		{ 0, 40, D3DDECLTYPE_FLOAT2, D3DDECLMETHOD_DEFAULT, D3DDECLUSAGE_TEXCOORD, 0},
		D3DDECL_END()};

	D3DVERTEXELEMENT9 vMESHDECL[] = {
		{ 0, 0, D3DDECLTYPE_FLOAT3, D3DDECLMETHOD_DEFAULT, D3DDECLUSAGE_POSITION, 0},
		{ 0, 12, D3DDECLTYPE_FLOAT3, D3DDECLMETHOD_DEFAULT, D3DDECLUSAGE_NORMAL, 0},
		{ 0, 24, D3DDECLTYPE_FLOAT2, D3DDECLMETHOD_DEFAULT, D3DDECLUSAGE_TEXCOORD, 0},
		{ 0, 32, D3DDECLTYPE_FLOAT2, D3DDECLMETHOD_DEFAULT, D3DDECLUSAGE_TEXCOORD, 1},
		D3DDECL_END()};

	D3DVERTEXELEMENT9 vLDECL[] = {
		{ 0, 0, D3DDECLTYPE_FLOAT3, D3DDECLMETHOD_DEFAULT, D3DDECLUSAGE_POSITION, 0},
		{ 1, 0, D3DDECLTYPE_D3DCOLOR, D3DDECLMETHOD_DEFAULT, D3DDECLUSAGE_COLOR, 0},
		{ 2, 0, D3DDECLTYPE_FLOAT2, D3DDECLMETHOD_DEFAULT, D3DDECLUSAGE_TEXCOORD, 0},
		D3DDECL_END()};

	LPD3DVERTEXELEMENT9 pDECL[] = {
		vWMESHDECL,
		vMESHDECL,
		vLDECL};

	for( int i=0; i<VS_COUNT; i++)
	{
		m_pDevice->CreateVertexDeclaration(
			pDECL[i],
			&m_pDECL[i]);
	}

	m_pMainWnd = pWnd;
	InitBACK(&d3ddm);

	return TRUE;
}

BOOL CD3DDevice::Reset()
{
	D3DDISPLAYMODE d3ddm;

	if(!m_pDevice)
		return FALSE;

	if( m_pDevice->TestCooperativeLevel() == D3DERR_DEVICELOST )
		return FALSE;

	if(!GetDesktopMode(&d3ddm))

	{
		ReleaseDevice();
		return FALSE;
	}




	if(!m_option.m_bWindowedMode)







		d3ddm.Format = D3DFMT_X8R8G8B8;


	ZeroMemory( &m_vPRESENT, sizeof(m_vPRESENT));
	d3ddm.Width = m_option.m_dwScreenX;
	d3ddm.Height = m_option.m_dwScreenY;

	m_vPRESENT.PresentationInterval = m_option.m_dwPresentationInterval;
	m_vPRESENT.SwapEffect = (m_vCAPS.Caps3 & D3DCAPS3_ALPHA_FULLSCREEN_FLIP_OR_DISCARD && m_vCAPS.DevCaps & D3DDEVCAPS_EXECUTEVIDEOMEMORY) ? D3DSWAPEFFECT_DISCARD : D3DSWAPEFFECT_COPY;


	m_vPRESENT.Windowed = m_option.m_bWindowedMode;
	m_vPRESENT.BackBufferWidth = d3ddm.Width;
	m_vPRESENT.BackBufferHeight = d3ddm.Height;
	m_vPRESENT.BackBufferFormat = d3ddm.Format;

	m_vPRESENT.FullScreen_RefreshRateInHz = D3DPRESENT_RATE_DEFAULT;

	if (!m_vPRESENT.Windowed)
		m_vPRESENT.FullScreen_RefreshRateInHz = d3ddm.RefreshRate;


	m_vPRESENT.AutoDepthStencilFormat = GetBestZFormat(
		D3DADAPTER_DEFAULT,
		D3DDEVTYPE_HAL,
		d3ddm.Format);

	m_vPRESENT.EnableAutoDepthStencil = TRUE;
	ReleaseBACK();

	if(FAILED(m_pDevice->Reset(&m_vPRESENT)))
	{
		ReleaseDevice();
		return FALSE;
	}

	m_pDevice->GetDeviceCaps(&m_vCAPS);
	InitAnisoCaps();
	ApplyGammaRamp();
	InitBACK(&d3ddm);

	// A device reset returns SW-VP mode to its default (FALSE); invalidate the
	// cached state so the next ApplySWVP re-syncs rather than skipping a needed set.
	CTachyonMesh::m_bCurSWVP = 0xFF;

	return TRUE;
}

BOOL CD3DDevice::ResetHost()
{
	if(m_pMainWnd)
		return ((CTachyonWnd *) m_pMainWnd)->ResetDevices();

	return FALSE;
}

void CD3DDevice::ReleaseDevice()
{
	CD3DLight::SetDevice(NULL);
	ReleaseBACK();

	for( int i=0; i<VS_COUNT; i++)
	{
		if(m_pDECL[i])
		{
			m_pDECL[i]->Release();
			m_pDECL[i] = NULL;
		}
	}

	if(m_pDevice)
	{
		m_pDevice->Release();
		m_pDevice = NULL;
	}

	ZeroMemory( &m_vPRESENT, sizeof(m_vPRESENT));
	ZeroMemory( &m_vCAPS, sizeof(D3DCAPS9));
}

LPTTEXTURE CD3DDevice::LoadTexture( LPBYTE pResData,
										    UINT nLength,
											UINT nMipLevels)
{
	LPTTEXTURE pResult = NULL;

	if( !pResData || nLength <= 0 )
		return pResult;

	D3DXCreateTextureFromFileInMemoryEx(
		m_pDevice,
		pResData,
		nLength,
		D3DX_DEFAULT,
		D3DX_DEFAULT,
		nMipLevels, 0,
		D3DFMT_DXT3,
		D3DPOOL_MANAGED,
		D3DX_FILTER_NONE,
		D3DX_DEFAULT,
		0, NULL,
		NULL,
		&pResult);

	return pResult;
}

void CD3DDevice::InitAnisoCaps()
{
	m_dwWorldAniso = 0;
	m_WorldMinFilter = D3DTEXF_LINEAR;

	if( m_option.m_bAniso &&
		(m_vCAPS.RasterCaps & D3DPRASTERCAPS_ANISOTROPY) &&
		m_vCAPS.MaxAnisotropy > 1 )
	{
		m_dwWorldAniso = (m_vCAPS.MaxAnisotropy > 16) ? 16 : m_vCAPS.MaxAnisotropy;
		m_WorldMinFilter = D3DTEXF_ANISOTROPIC;
	}

	// MAXANISOTROPY is never touched by the per-draw paths and a device Reset returns it to
	// 1, so (re)apply it on the pixel samplers the world surfaces use (0..7) whenever the
	// device is (re)created. The per-draw MINFILTER (m_WorldMinFilter) is what actually
	// enables anisotropy for a given surface.
	if( m_dwWorldAniso && m_pDevice )
		for( DWORD s = 0; s < 8; ++s )
			m_pDevice->SetSamplerState( s, D3DSAMP_MAXANISOTROPY, m_dwWorldAniso);
}

void CD3DDevice::ApplyGammaRamp()
{
	// D3D9 gamma ramps only take effect on a fullscreen device that advertises the
	// FULLSCREENGAMMA cap. Skip entirely when the controls are at their identity defaults
	// so windowed play and unconfigured installs are unaffected.
	if( !m_pDevice ||
		m_option.m_bWindowedMode ||
		!(m_vCAPS.Caps2 & D3DCAPS2_FULLSCREENGAMMA) ||
		(m_fBrightness == 1.0f && m_fContrast == 1.0f && m_fGamma == 1.0f) )
		return;

	FLOAT fInvGamma = (m_fGamma > 0.0f) ? (1.0f / m_fGamma) : 1.0f;

	D3DGAMMARAMP vRAMP;
	for( int i = 0; i < 256; ++i )
	{
		FLOAT v = i / 255.0f;

		v = (FLOAT) pow( v, fInvGamma);			// gamma
		v = (v - 0.5f) * m_fContrast + 0.5f;	// contrast about mid-grey
		v = v * m_fBrightness;					// brightness

		if( v < 0.0f ) v = 0.0f;
		if( v > 1.0f ) v = 1.0f;

		WORD w = (WORD) (v * 65535.0f);
		vRAMP.red[i] = vRAMP.green[i] = vRAMP.blue[i] = w;
	}

	m_pDevice->SetGammaRamp( 0, D3DSGR_NO_CALIBRATION, &vRAMP);
}

void CD3DDevice::InitCAPS()
{
	// System and video memory only feed the texture-detail / shader thresholds (1GB, 2GB, 256MB).
	// This used to query the DxDiag provider (with WHQL checks), which is slow at startup.
	MEMORYSTATUSEX vSTATUS;

	ZeroMemory( &vSTATUS, sizeof(MEMORYSTATUSEX));
	vSTATUS.dwLength = sizeof(MEMORYSTATUSEX);

	if(GlobalMemoryStatusEx(&vSTATUS))
		m_lSYSMEM = vSTATUS.ullTotalPhys;

	// Same unit as DxDiag's szDisplayMemoryEnglish (MB, dedicated + shared).
	if(m_pDevice)
		m_lVIDEOMEM = ULONGLONG(m_pDevice->GetAvailableTextureMem()) / (1024 * 1024);
}
