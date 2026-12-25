using System;
using Oracle.Core;
using Xunit;

namespace Oracle.Tests;

public class OracleTextTests
{
    [Fact]
    public void Reverse_ReversesCharacters() =>
        Assert.Equal("olleH", OracleText.Reverse("Hello"));

    [Fact]
    public void Reverse_EmptyString_IsEmpty() =>
        Assert.Equal(string.Empty, OracleText.Reverse(string.Empty));

    [Theory]
    [InlineData("A man a plan a canal Panama", true)]
    [InlineData("not a palindrome", false)]
    public void IsPalindrome_DetectsPalindromes(string input, bool expected) =>
        Assert.Equal(expected, OracleText.IsPalindrome(input));

    [Fact]
    public void Sum_AddsValues() =>
        Assert.Equal(14, OracleText.Sum(new[] { 3, 1, 4, 1, 5 }));

    [Fact]
    public void Sum_Empty_IsZero() =>
        Assert.Equal(0, OracleText.Sum(Array.Empty<int>()));
}
