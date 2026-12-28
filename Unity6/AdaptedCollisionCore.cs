// Derived directly from Player.cs (Another-Axiom/GorillaLocomotion), MIT License
// Copyright (c) 2021 Another-Axiom. See the repository LICENSE for the original MIT notice.
// Changes: callback filtered casts, return first hit for contact normal/event, no mutable scene singleton.
using UnityEngine;
namespace GorillaLocomotionX {
 public static class AdaptedCollisionCore {
    public delegate bool FilteredCast(Vector3 start,float radius,Vector3 direction,float distance,out RaycastHit hit);
    public static bool IterativeCollisionSphereCast(Vector3 startPosition,float sphereRadius,Vector3 movementVector,float precision,out Vector3 endPosition,out RaycastHit firstHit,bool singleHand,float defaultSlideFactor,FilteredCast cast) {
        firstHit=default;
        if(movementVector.sqrMagnitude<1e-10f){endPosition=startPosition;return false;}
        // First spherecast from starting to final position.
        if(CollisionsSphereCast(startPosition,sphereRadius*precision,movementVector,precision,out endPosition,out firstHit,cast)) {
            Vector3 firstPosition=endPosition;
            float slipPercentage=!singleHand?defaultSlideFactor:.001f;
            Vector3 movementToProjectedAboveCollisionPlane=Vector3.ProjectOnPlane(startPosition+movementVector-firstPosition,firstHit.normal)*slipPercentage;
            if(CollisionsSphereCast(endPosition,sphereRadius,movementToProjectedAboveCollisionPlane,precision*precision,out endPosition,out _,cast))return true;
            else if(CollisionsSphereCast(movementToProjectedAboveCollisionPlane+firstPosition,sphereRadius,startPosition+movementVector-(movementToProjectedAboveCollisionPlane+firstPosition),precision*precision*precision,out endPosition,out _,cast))return true;
            else {endPosition=firstPosition;return true;}
        }
        // Smaller sanity-check spherecast accounts for starting on a contact surface.
        else if(CollisionsSphereCast(startPosition,sphereRadius*precision*.66f,movementVector.normalized*(movementVector.magnitude+sphereRadius*precision*.34f),precision*.66f,out endPosition,out firstHit,cast)) {
            if(Vector3.Dot(movementVector,firstHit.normal)<0){endPosition=startPosition;return true;}
        }
        endPosition=startPosition+movementVector;firstHit=default;return false;
    }
    static bool CollisionsSphereCast(Vector3 startPosition,float sphereRadius,Vector3 movementVector,float precision,out Vector3 finalPosition,out RaycastHit hitInfo,FilteredCast cast) {
        finalPosition=startPosition+movementVector;hitInfo=default;
        if(movementVector.sqrMagnitude<1e-10f)return false;
        // Initial spherecast and inner precision test (same three-pass method as Player.cs).
        if(cast(startPosition,sphereRadius*precision,movementVector.normalized,movementVector.magnitude+sphereRadius*(1-precision),out hitInfo)) {
            finalPosition=hitInfo.point+hitInfo.normal*(sphereRadius+.002f);
            Vector3 to=finalPosition-startPosition;float distance=to.magnitude;
            if(distance>.0001f&&cast(startPosition,sphereRadius*precision*precision,to.normalized,distance+sphereRadius*(1-precision*precision),out RaycastHit innerHit)&&innerHit.distance<distance-.002f) {
                finalPosition=startPosition+to.normalized*Mathf.Max(0,innerHit.distance-sphereRadius*(1-precision*precision));hitInfo=innerHit;
            }
            return true;
        }
        // Anti clipping test. Restrict to real movement instead of extra reach so withdrawal never re-pins the hand.
        else if(cast(startPosition,0,movementVector.normalized,movementVector.magnitude,out hitInfo)){
            finalPosition=hitInfo.point+hitInfo.normal*(sphereRadius+.002f);return true;
        }
        else {finalPosition=startPosition+movementVector;return false;}
    }
 }
}

