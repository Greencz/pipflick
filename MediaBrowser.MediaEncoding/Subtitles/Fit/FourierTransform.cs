using System;
using System.Numerics;

namespace MediaBrowser.MediaEncoding.Subtitles.Fit;

/// <summary>
/// A fast Fourier transform for one length, which has to be a power of two.
/// </summary>
public sealed class FourierTransform
{
    private readonly Complex[] _factors;
    private readonly int[] _reversed;

    /// <summary>
    /// Initializes a new instance of the <see cref="FourierTransform"/> class.
    /// </summary>
    /// <param name="length">The length.</param>
    public FourierTransform(int length)
    {
        if (!BitOperations.IsPow2(length) || length < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        Length = length;
        _factors = new Complex[length / 2];
        for (var i = 0; i < _factors.Length; i++)
        {
            _factors[i] = Complex.FromPolarCoordinates(1, -2 * Math.PI * i / length);
        }

        _reversed = new int[length];
        var bits = BitOperations.Log2((uint)length);
        for (var i = 0; i < length; i++)
        {
            _reversed[i] = (_reversed[i >> 1] >> 1) | ((i & 1) << (bits - 1));
        }
    }

    /// <summary>
    /// Gets the length.
    /// </summary>
    public int Length { get; }

    /// <summary>
    /// Transforms in place.
    /// </summary>
    /// <param name="data">The data.</param>
    public void Forward(Span<Complex> data)
    {
        for (var i = 0; i < Length; i++)
        {
            var j = _reversed[i];
            if (i < j)
            {
                (data[i], data[j]) = (data[j], data[i]);
            }
        }

        for (var half = 1; half < Length; half <<= 1)
        {
            var step = Length / (half << 1);
            for (var start = 0; start < Length; start += half << 1)
            {
                for (var i = 0; i < half; i++)
                {
                    var low = data[start + i];
                    var high = data[start + i + half] * _factors[i * step];
                    data[start + i] = low + high;
                    data[start + i + half] = low - high;
                }
            }
        }
    }

    /// <summary>
    /// Transforms back in place. Only for data whose result has no imaginary part, and without dividing by the length.
    /// </summary>
    /// <param name="data">The data.</param>
    public void BackToReal(Span<Complex> data)
    {
        // The other direction is the same with the imaginary part turned round, and the result has none
        for (var i = 0; i < Length; i++)
        {
            data[i] = Complex.Conjugate(data[i]);
        }

        Forward(data);
    }
}
