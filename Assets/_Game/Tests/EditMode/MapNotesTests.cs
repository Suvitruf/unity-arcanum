using System;
using Arcanum.Formats.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    public class MapNotesTests
    {
        [Test]
        public void IdsCountUpFromTwoHundred()
        {
            var notes = new TownMapNotes();
            Assert.AreEqual(200, notes.Add(10, 10, MapNoteType.Quest, "a", MapNote.SystemFlag).Id);
            Assert.AreEqual(201, notes.Add(50, 50, MapNoteType.Quest, "b", MapNote.SystemFlag).Id);
            Assert.AreEqual(202, notes.NextId);
        }

        [Test]
        public void HitBoxIsNinePixelsInclusiveAndPrefersTheNewestNote()
        {
            var notes = new TownMapNotes();
            notes.Add(100, 100, MapNoteType.Quest, "old", 0);
            notes.Add(110, 100, MapNoteType.Quest, "new", 0);
            Assert.AreEqual("old", notes.Find(91, 109).Text);
            Assert.IsNull(notes.Find(90, 100));
            Assert.IsNull(notes.Find(100, 110));
            Assert.AreEqual("new", notes.Find(105, 100).Text, "both are in range: the later one wins");
        }

        [Test]
        public void AddingIsRefusedAtOneHundredNinetyNine()
        {
            var notes = new TownMapNotes();
            for (int i = 0; i < TownMapNotes.Capacity; i++) Assert.IsNotNull(notes.Add(i * 30, 0, MapNoteType.Quest, "", 0));
            Assert.IsNull(notes.Add(0, 500, MapNoteType.Quest, "", 0));
            Assert.AreEqual(199, notes.Notes.Count);
        }

        [Test]
        public void RemovingANoteMovesTheLaterOnesUpAndKeepsTheIdCounter()
        {
            var notes = new TownMapNotes();
            notes.Add(10, 10, MapNoteType.Note, "a", 0);
            MapNote second = notes.Add(50, 50, MapNoteType.Skull, "b", 0);
            notes.Add(90, 90, MapNoteType.Chest, "c", 0);
            Assert.IsTrue(notes.Remove(second.Id));
            Assert.IsFalse(notes.Remove(second.Id));
            Assert.AreEqual(2, notes.Notes.Count);
            Assert.AreEqual("c", notes.Notes[1].Text);
            Assert.AreEqual(203, notes.Add(0, 0, MapNoteType.Note, "d", 0).Id, "ids are never reused");
        }

        [Test]
        public void ATextOfSpacesIsNoText()
        {
            Assert.IsFalse(TownMapNotes.HasText(null));
            Assert.IsFalse(TownMapNotes.HasText(""));
            Assert.IsFalse(TownMapNotes.HasText("   "));
            Assert.IsTrue(TownMapNotes.HasText("  x "));
        }

        [Test]
        public void AWiderBoxFindsNotesOnAScaledMap()
        {
            var notes = new TownMapNotes();
            notes.Add(100, 100, MapNoteType.Note, "a", 0);
            Assert.IsNull(notes.Find(130, 100));
            Assert.AreEqual("a", notes.Find(130, 100, 36).Text);
        }

        [Test]
        public void FileLayoutMatchesTheEngine()
        {
            var notes = new TownMapNotes();
            notes.Add(321, 654, MapNoteType.Quest, "Inn", MapNote.SystemFlag);
            byte[] file = notes.Write();

            Assert.AreEqual(8 + 40 + 3, file.Length);
            Assert.AreEqual(1, BitConverter.ToInt32(file, 0), "count");
            Assert.AreEqual(201, BitConverter.ToInt32(file, 4), "next id");
            Assert.AreEqual(200, BitConverter.ToInt32(file, 8), "id");
            Assert.AreEqual(2, BitConverter.ToInt32(file, 12), "flags");
            Assert.AreEqual(321, BitConverter.ToInt32(file, 16), "x");
            Assert.AreEqual(654, BitConverter.ToInt32(file, 20), "y");
            Assert.AreEqual(321, BitConverter.ToInt32(file, 24), "label x");
            Assert.AreEqual(654, BitConverter.ToInt32(file, 28), "label y");
            Assert.AreEqual(222, BitConverter.ToInt32(file, 32), "label width");
            Assert.AreEqual(50, BitConverter.ToInt32(file, 36), "label height");
            Assert.AreEqual(3, BitConverter.ToInt32(file, 40), "type");
            Assert.AreEqual(3, BitConverter.ToInt32(file, 44), "text length");
            Assert.AreEqual((byte)'I', file[48]);
        }

        [Test]
        public void RoundTripKeepsNotesAndDropsTheRuntimeFlag()
        {
            var notes = new TownMapNotes();
            notes.Add(1, 2, MapNoteType.Quest, "Café sign", MapNote.SystemFlag | MapNote.RuntimeLabelFlag);
            notes.Add(30, 40, MapNoteType.Skull, "", 0);

            TownMapNotes read = TownMapNotes.Read(notes.Write());
            Assert.AreEqual(2, read.Notes.Count);
            Assert.AreEqual(202, read.NextId);
            Assert.AreEqual("Café sign", read.Notes[0].Text);
            Assert.AreEqual(MapNote.SystemFlag, read.Notes[0].Flags);
            Assert.AreEqual(MapNoteType.Skull, read.Notes[1].Type);
            Assert.AreEqual(30, read.Notes[1].X);
            Assert.AreEqual(40, read.Notes[1].Y);
        }

        [Test]
        public void MissingOrTruncatedFileGivesWhatCouldBeRead()
        {
            Assert.AreEqual(0, TownMapNotes.Read(null).Notes.Count);
            var notes = new TownMapNotes();
            notes.Add(1, 2, MapNoteType.Quest, "first", 0);
            notes.Add(3, 4, MapNoteType.Quest, "second", 0);
            byte[] file = notes.Write();
            Array.Resize(ref file, file.Length - 3);
            Assert.AreEqual(1, TownMapNotes.Read(file).Notes.Count);
        }
    }
}
