#pragma once

// 240x240 pages with a 112px mascot and separate 5H and Weekly panels.
namespace DualQuotaLayout {
constexpr int PetX=(240-112)/2, PetY=54;
constexpr int PanelHeight=21, PanelGap=8, WeeklyTop=201;
constexpr int panelTop(int row) {
  return row==0 ? WeeklyTop-PanelHeight-PanelGap : WeeklyTop;
}
static_assert(PetY+112<=panelTop(0), "Keep partial mascot redraws clear of 5H");
}
