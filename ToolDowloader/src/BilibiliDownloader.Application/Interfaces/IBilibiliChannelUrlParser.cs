using BilibiliDownloader.Domain.Models;

namespace BilibiliDownloader.Application.Interfaces;

public interface IBilibiliChannelUrlParser
{
    BilibiliChannelInput Parse(string input);
}
