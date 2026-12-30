namespace Reforged.Simulation;

/// <summary>An object's own numbers from the original: how far it sees (mm), its health, what is heard and seen as it falls, and whether a ruin stays.</summary>
public readonly record struct ObjectTraits(int SightMm,int Health,int Sound,int Effect,bool Stays);
