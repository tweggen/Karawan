using System;
using System.Collections.Generic;
using System.Numerics;
using engine;
using engine.behave;
using builtin.extensions;
using static engine.Logger;

namespace builtin.tools;


/**
 * Implement a navigator for a run between two points.
 * Can take several objects that shall be navigated along that way.
 *
 * Segment navigator may be used over large distances. To avoid a continuous
 * iteration over the behavior, we will need to be able to derive the position/state
 * from the "absolute" time. 
 */
public class SegmentNavigator : INavigator
{
    private object _lo = new();
    
    private float _absolutePos = 0f;

    /*
     * The properties of the current segment as computed by
     * _prepareSegment
     */
    private float _distance = 0f;
    private Vector3 _vForward;
    private Vector3 _vuForward;

    private Vector3 _vPosition;
    private Quaternion _qOrientation;

    private SegmentEnd? _a = null;
    private SegmentEnd? _b = null;

    private int _idxNextSegment;
    
    private readonly List<SegmentEnd> _listSegments;
    private readonly SegmentRoute _segmentRoute;
    public required SegmentRoute SegmentRoute
    {
        get => _segmentRoute;
        init
        {
            if (value.Segments.Count < 2)
            {
                ErrorThrow("List of segments must contain at least 2 items.", m => new ArgumentException(m));
            }
            
            _segmentRoute = value;
            _listSegments = value.Segments;
        }
    }

    private PositionDescription _roPosition = null;
    private PositionDescription _position = null;

    /**
     * The current position of the navigator.
     * If not set up at startup time, the navigation starts at the native start of the route.
     */
    public PositionDescription? Position
    {
        get
        {
            lock (_lo)
            {
                if (null == _roPosition)
                {
                    if (null != _position)
                    {
                        _roPosition = new PositionDescription(_position);
                    }
                }

                return _roPosition;
            }
        }
        set
        {
            lock (_lo)
            {
                _position = new PositionDescription(value);
                _roPosition = null;
            }
        }
    }
    

    private float _speed = 50f;
    public float Speed
    {
        get => _speed;
        set => _speed = value;
    }


    /*
     * Transient lateral push applied to the computed segment position. Used
     * to make NPCs step out of the player's way without leaving the route.
     * Decays linearly to zero over its lifetime.
     */
    private Vector3 _lateralOffsetDirection = Vector3.Zero;
    private float _lateralOffsetMagnitude = 0f;
    private float _lateralOffsetRemainingSeconds = 0f;
    private float _lateralOffsetTotalSeconds = 0f;
    private const float _maxLateralOffsetMagnitude = 0.6f;


    /**
     * Apply a transient lateral offset to the navigator. New bumps refresh
     * the timer and add to the current offset; total magnitude is capped at
     * 0.6 m so the NPC cannot be pushed arbitrarily far off-route.
     */
    public void ApplyLateralBump(Vector3 direction, float magnitude, float durationSeconds)
    {
        if (durationSeconds <= 0f) return;
        direction.Y = 0f;
        float dirLen = direction.Length();
        if (dirLen < 0.0001f) return;
        direction /= dirLen;

        lock (_lo)
        {
            float remainingFactor = _lateralOffsetTotalSeconds > 0f
                ? Single.Max(0f, _lateralOffsetRemainingSeconds / _lateralOffsetTotalSeconds)
                : 0f;
            Vector3 carryover = _lateralOffsetDirection * _lateralOffsetMagnitude * remainingFactor;
            Vector3 combined = carryover + direction * magnitude;
            float combinedLen = combined.Length();
            if (combinedLen > _maxLateralOffsetMagnitude)
            {
                combined = combined / combinedLen * _maxLateralOffsetMagnitude;
                combinedLen = _maxLateralOffsetMagnitude;
            }

            if (combinedLen > 0.0001f)
            {
                _lateralOffsetDirection = combined / combinedLen;
                _lateralOffsetMagnitude = combinedLen;
            }
            _lateralOffsetTotalSeconds = durationSeconds;
            _lateralOffsetRemainingSeconds = durationSeconds;
        }
    }


    public void NavigatorGetTransformation(out System.Numerics.Vector3 position, out Quaternion orientation)
    {
        position = _vPosition;
        orientation = _qOrientation;
    }

    
    public void NavigatorSetTransformation(System.Numerics.Vector3 vPos3, Quaternion qOrientation)
    {
        // Not supported.
    }


    private void _resetTravel()
    {
        _a = null;
        _b = null;
    }


    /*
     * KAR-509: two consecutive waypoints at one position - an NPC standing on the lane end its
     * route starts with, a destination on the last lane end - make a segment of length 0.
     * Dividing by it made the walker's position and orientation NaN for good. A segment that
     * short keeps the previous direction, and the walker stands at its end.
     */
    private const float MinSegmentLength = 0.0001f;

    private void _prepareSegment(float relativePosition = 0)
    {
        _vForward = (_b.Position - _a.Position);
        _distance = _vForward.Length();
        if (_distance >= MinSegmentLength)
        {
            _vuForward = _vForward / _distance;
        }
        else if (!float.IsFinite(_vuForward.X) || _vuForward.LengthSquared() < 0.5f)
        {
            _vuForward = Vector3.UnitX;
        }
        _absolutePos = relativePosition * _distance;
    }



    private void _setABFromIndex(int idx, out SegmentEnd a, out SegmentEnd b, out int idxNextSegment)
    {
        int l = _listSegments.Count;
        a = _listSegments[(idx+0) % l];
        b = _listSegments[(idx+1) % l];
        idxNextSegment = (idx+2) % l;
    }


    private PositionDescription _defaultPosition()
    {
        int defaultStartIndex = 0;
        float defaultStartRelative = 0f;

        var seg0 = _listSegments[defaultStartIndex];

        if (seg0.PositionDescription != null)
        {
            return new PositionDescription(seg0.PositionDescription);
        }
        else
        {
            /*
             * Unfortunately, this lacks any semantic information.
             */
            return new PositionDescription()
            {
                Position = seg0.Position,
                Orientation = Quaternion.CreateFromRotationMatrix(
                    Matrix4x4Extensions.CreateFromUnitAxis(
                        seg0.Right, seg0.Up, Vector3.Cross(seg0.Right, seg0.Up)))
            };
        }
    }
    

    /**
     * Make sure we have a position record.
     * If we do not have any, create the default from the segment list.
     */
    private void _ensurePosition()
    {
        lock (_lo)
        {
            if (null == _position)
            {
                _position = _defaultPosition();
                _roPosition = null;
            }
        }
    }
    

    /**
     * Setup the initial segment. This is called once to initialize the route.
     * If no start position is known, it is loaded from Position.
     * If Position is not defined, it is reset to the native starting point. 
     */
    private void _setStartSegment()
    {
        _ensurePosition();
        _setABFromIndex(_position.QuarterDelimIndex, out _a, out _b, out _idxNextSegment);
    }


    private void _shiftForward()
    {
        _a = _b;
        _b = null;
    }


    private void _setNextSegment()
    {
        _b = _listSegments[_idxNextSegment];
        _idxNextSegment = (_idxNextSegment + 1) % _listSegments.Count;
    }
    
    
    public void NavigatorBehave(float dt)
    {
        float totalTogo = dt * _speed;

        if (null == _a)
        {
            _setStartSegment();
            _prepareSegment(_position.QuarterDelimPos);
        }
            
        while (totalTogo > 0.001)
        {
            float togo;
            float direction;
            bool doTurnaround = false;

            togo = _distance - _absolutePos;
            direction = 1f;

            togo = Single.Min(totalTogo, togo);
            _absolutePos += direction * togo;
            totalTogo -= togo;

            if (Single.Abs(_absolutePos - _distance) < 0.001)
            {
                doTurnaround = true;
            }

            if (doTurnaround)
            {
                _shiftForward();
                _setNextSegment();
                _prepareSegment();
            }
        }
        
        /*
         * Save for navigation.
         */

        float relativePos = _distance >= MinSegmentLength ? _absolutePos / _distance : 1f;
        _vPosition = _a.Position + (_b.Position - _a.Position) * relativePos;
        _qOrientation = Quaternion.CreateFromRotationMatrix(
            Matrix4x4.CreateWorld(
                Vector3.Zero,
                _vuForward,
                new Vector3(0f, 1f, 0f)));

        /*
         * Apply transient lateral offset, decaying linearly to zero.
         */
        lock (_lo)
        {
            if (_lateralOffsetRemainingSeconds > 0f)
            {
                _lateralOffsetRemainingSeconds = Single.Max(
                    0f, _lateralOffsetRemainingSeconds - dt);
                float factor = _lateralOffsetTotalSeconds > 0f
                    ? _lateralOffsetRemainingSeconds / _lateralOffsetTotalSeconds
                    : 0f;
                _vPosition += _lateralOffsetDirection * _lateralOffsetMagnitude * factor;
            }
        }
        
        /*
         * Update semantic position
         */
        lock (_lo)
        {
            /*
             * Fragment, cluster and quarter stay the same.
             */
            
            _position.QuarterDelimIndex = (_idxNextSegment+_listSegments.Count-2) % _listSegments.Count;
            _position.QuarterDelimPos = relativePos;

            if (_position.Quarter != null)
            {
                _position.QuarterDelim = _position.Quarter.GetDelims()[_position.QuarterDelimIndex];
                _position.Stroke = _position.QuarterDelim.Stroke;
            }

            if (_position.StreetPoint != null)
            {
                _position.StreetPointId = _position.StreetPoint.Id;
                _position.StreetPoint = _position.QuarterDelim.StreetPoint;
            }
            
            _position.Position = _vPosition;
            _position.Orientation = _qOrientation;
            
            /*
             * Invalidate ro copy.
             */
            _roPosition = null;
        }
    }


    public void NavigatorLoad()
    {
        _resetTravel();
    }
}
