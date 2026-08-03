namespace ComicBlaze.Components;

public record ComicReaderPage(int Index, string Name, string ContentType, byte[] Bytes);

public record ComicPageIndex(string Name, string ContentType);
