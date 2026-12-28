// Derived from Another-Axiom/GorillaLocomotion (MIT). Copyright (c) 2021 Another-Axiom.
// Modified player integration: filtered collision, raw XR poses, release hysteresis. See LICENSE.
using UnityEngine;
using UnityEngine.XR;
using System.Collections.Generic;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using XRUsage=UnityEngine.XR.CommonUsages;
namespace GorillaLocomotionX {
[DisallowMultipleComponent, RequireComponent(typeof(CharacterController))]
public sealed class LocomotionPlayer : MonoBehaviour {
 public Camera eyes;
 public Transform leftTarget,rightTarget;
 // Solved hand targets are optional; raw targets are never collision-clamped.
 public Transform leftRawTarget,rightRawTarget;
 public Transform[] ignoredRoots;
 public Collider[] ignoredColliders;
 public bool sceneHandTesting=true;
 [Min(.02f)] public float handRadius=.145f;
 [Min(.10f)] public float reach=1.56f;
 public float maxContactSpeed=6.3f,maxThrowSpeed=5.2f,gravity=15;
 public LayerMask surfaces=1;public LayerMask excludedLayers=0;public float headRadius=.17f;
 public float deviceOriginEyeHeight=1.6f;
 public bool snapTurn=true,resetWhenFalling=true,contactHaptics=true;
 public float snapTurnDegrees=30f,fallResetY=-2f;
 [Range(0,1)] public float contactHapticAmplitude=.12f;
 public float contactHapticDuration=.035f;
 public float jumpMultiplier=1.20f,velocityLimit=.42f,defaultSlideFactor=.03f,defaultPrecision=.995f,unStickDistance=.75f,releaseDistance=.038f;
 public event System.Action<Vector3,Collider> HandContact;
 sealed class Hand {
   public Vector3 rawLocal,rawWorld,lastLocal,solved,anchor,normal;
   public Quaternion rotation;
   public Collider surface;
   public bool tracked,contact,holding;
   public float rearm;
 }
 readonly Hand left=new Hand(),right=new Hand();
 CharacterController body;
 SphereCollider probe;
 Vector3 velocity,spawn,previousHead,averageVelocity;
 bool wasXR,headValid,turnHeld,wasContact;
 float pitch,nextCollisionRefresh,lastFloorOffset=-999f;
 readonly Vector3[] velocityHistory=new Vector3[6];
 int velocityIndex,velocityCount;
 readonly List<XRInputSubsystem> xrInputs=new List<XRInputSubsystem>();
 readonly RaycastHit[] hits=new RaycastHit[64],groundHits=new RaycastHit[32];
 readonly Collider[] overlaps=new Collider[64];
 readonly HashSet<Collider> ignored=new HashSet<Collider>();
#if UNITY_EDITOR
 bool editorSimulating;
#endif
 public bool UsingXR=>wasXR;
 public bool IsHandTouching(bool forLeftHand)=>(forLeftHand?left:right).contact;
 public bool IsHandTracked(bool forLeftHand)=>(forLeftHand?left:right).tracked;
 public Vector3 CurrentVelocity=>velocity;
 public Vector3 PushVelocity=>averageVelocity;
 public bool TryGetTrackedHand(bool forLeftHand,out Vector3 position,out Quaternion rotation){
   Hand hand=forLeftHand?left:right;
   if(wasXR){position=hand.rawWorld;rotation=hand.rotation;return hand.tracked;}
   Transform marker=forLeftHand?(leftRawTarget?leftRawTarget:leftTarget):(rightRawTarget?rightRawTarget:rightTarget);position=marker?marker.position:Vector3.zero;rotation=marker?marker.rotation:Quaternion.identity;return marker;
 }
 public void ReleaseHandSupport(bool forLeftHand){Release(forLeftHand?left:right,.10f);}
 public void SetHandHolding(bool forLeftHand,bool held){Hand h=forLeftHand?left:right;h.holding=held;if(held)Release(h,.10f);}
 void Awake(){
   body=GetComponent<CharacterController>();spawn=transform.position;
   if(!eyes)eyes=GetComponentInChildren<Camera>();
   if(!eyes||eyes.transform.parent!=transform){Debug.LogError("LocomotionPlayer requires a Camera directly beneath the tracking-root GameObject.",this);enabled=false;return;}
   body.radius=headRadius;body.height=headRadius*2.01f;body.stepOffset=0;body.minMoveDistance=0;
   var helper=new GameObject("Locomotion query only");helper.hideFlags=HideFlags.HideAndDontSave;helper.transform.SetParent(transform,false);
   probe=helper.AddComponent<SphereCollider>();probe.enabled=false;
   RefreshIgnored();
 }
 void Start(){ConfigureOrigin();}
 void RefreshIgnored(){
   ignored.RemoveWhere(c=>!c);
   foreach(var c in GetComponentsInChildren<Collider>(true))Ignore(c);
   if(ignoredRoots!=null)foreach(var root in ignoredRoots)if(root)foreach(var c in root.GetComponentsInChildren<Collider>(true))Ignore(c);
   if(ignoredColliders!=null)foreach(var c in ignoredColliders)Ignore(c);
 }
 void Ignore(Collider c){if(!c||c==body||c==probe)return;ignored.Add(c);if(body.enabled&&c.enabled&&c.gameObject.activeInHierarchy&&!Physics.GetIgnoreCollision(body,c))Physics.IgnoreCollision(body,c,true);}
 bool Surface(Collider c){
   return c&&c!=body&&c!=probe&&!c.isTrigger&&!c.attachedRigidbody&&!ignored.Contains(c)&&!c.transform.IsChildOf(transform)&&
      !c.GetComponentInParent<CharacterController>()&&LayerAllowed(c.gameObject.layer);
 }
 bool LayerAllowed(int layer)=>((surfaces.value&~excludedLayers.value)&(1<<layer))!=0;
 int CollisionMask=>surfaces.value&~excludedLayers.value;
 void ConfigureOrigin(){
   xrInputs.Clear();SubsystemManager.GetSubsystems(xrInputs);
   foreach(var s in xrInputs)if(s.running)s.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor);
 }
 bool Read(XRNode n,out Vector3 p,out Quaternion q){
   p=Vector3.zero;q=Quaternion.identity;var d=InputDevices.GetDeviceAtXRNode(n);
   if(!d.isValid||!d.TryGetFeatureValue(XRUsage.devicePosition,out p))return false;
   if(d.TryGetFeatureValue(XRUsage.isTracked,out bool yes)&&!yes)return false;
   if(!d.TryGetFeatureValue(XRUsage.deviceRotation,out q))return false;
   return true;
 }
 float FloorOffset(){foreach(var s in xrInputs)if(s.running&&(s.GetTrackingOriginMode()&TrackingOriginModeFlags.Floor)!=0)return 0;return deviceOriginEyeHeight;}
 void Release(Hand h,float delay){h.contact=false;h.surface=null;h.rearm=Mathf.Max(h.rearm,delay);}
 void ResetTracking(){
   foreach(var h in new[]{left,right}){h.tracked=h.contact=false;h.surface=null;h.rearm=0;}
   wasContact=headValid=false;velocity=averageVelocity=Vector3.zero;
   System.Array.Clear(velocityHistory,0,velocityHistory.Length);velocityIndex=velocityCount=0;
 }
 void Update(){
#if UNITY_EDITOR
   if(editorSimulating)return;
#endif
   if(Time.time>nextCollisionRefresh){nextCollisionRefresh=Time.time+.30f;RefreshIgnored();}
   float dt=Mathf.Clamp(Time.deltaTime,.001f,.05f);
   bool tracked=Read(XRNode.Head,out var head,out var rot);
   if(!tracked&&XRSettings.isDeviceActive){if(!wasXR)ResetTracking();wasXR=true;left.tracked=right.tracked=false;Release(left,.10f);Release(right,.10f);return;}
   if(tracked!=wasXR){ResetTracking();wasXR=tracked;if(tracked)ConfigureOrigin();}
   if(tracked){
      float aboveFloor=FloorOffset();if(aboveFloor>0&&head.y>.75f&&head.y<2.1f)aboveFloor=0;
      if(Mathf.Abs(lastFloorOffset-aboveFloor)>.05f){lastFloorOffset=aboveFloor;ResetTracking();}
      head.y+=aboveFloor;bool l=Read(XRNode.LeftHand,out var lp,out var lr),r=Read(XRNode.RightHand,out var rp,out var rr);lp.y+=aboveFloor;rp.y+=aboveFloor;
      var d=InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
      if(snapTurn&&d.TryGetFeatureValue(XRUsage.primary2DAxis,out Vector2 stick)){
         if(!turnHeld&&Mathf.Abs(stick.x)>.75f){Vector3 pivot=eyes.transform.position;transform.Rotate(0,snapTurnDegrees*Mathf.Sign(stick.x),0);transform.position+=pivot-eyes.transform.position;ResetTracking();turnHeld=true;}
         if(Mathf.Abs(stick.x)<.25f)turnHeld=false;
      }
      VRFrame(head,rot,lp,lr,l,rp,rr,r,dt,false);
   }else Desktop(dt);
   if(resetWhenFalling&&transform.position.y<fallResetY){body.enabled=false;transform.position=spawn;body.enabled=true;ResetTracking();}

 }
 // Raw OpenXR controller pose in tracking coordinates; never derived from constrained follower.
 Vector3 Map(Vector3 p)=>p; // XR floor origin; exact 1:1 tracking, no automatic height adjustment.
 Vector3 Target(Vector3 local){
   Vector3 head=eyes.transform.localPosition;return transform.TransformPoint(head+Vector3.ClampMagnitude(local-head,Mathf.Max(reach,.10f)));
 }
 Vector3 RawWorld(Vector3 p)=>transform.TransformPoint(p);
 void VRFrame(Vector3 head,Quaternion hrot,Vector3 lp,Quaternion lr,bool lv,Vector3 rp,Quaternion rr,bool rv,float dt,bool editor){
   // No auto-height or re-centering: use measured physical floor tracking directly.
   head=Map(head);head.y=Mathf.Max(.20f,head.y);lp=Map(lp);rp=Map(rp);
   eyes.transform.localPosition=head;eyes.transform.localRotation=hrot;FitBody(head);
   Vector3 desiredHead=eyes.transform.position;
   if(headValid&&IterativeCollisionSphereCast(previousHead,headRadius,desiredHead-previousHead,defaultPrecision,out Vector3 finalHead,out _,false)){
      Vector3 prevent=finalHead-desiredHead;if(prevent.magnitude<.75f)MoveRig(prevent);
   }
   Prepare(left,lv,lp,lr,dt);Prepare(right,rv,rp,rr,dt);
   // Official GorillaLocomotion first pass: constrained hand displacement moves the rig oppositely.
   bool twoHands=left.contact&&right.contact;
   Vector3 dl=Solve(left,lv,Target(lp),twoHands,dt),dr=Solve(right,rv,Target(rp),twoHands,dt);
   int contacts=(left.contact?1:0)+(right.contact?1:0);
   Vector3 start=transform.position;
   if(contacts>0){
      Vector3 displacement=Vector3.ClampMagnitude((dl+dr)/contacts,maxContactSpeed*dt);
      MoveRig(displacement);
      StoreVelocity((transform.position-start)/dt);
      // Gorilla source velocity history and bounded jump multiplier; preserve recent impulse until lift-off.
      velocity=averageVelocity.magnitude>velocityLimit?Vector3.ClampMagnitude(averageVelocity*jumpMultiplier,maxThrowSpeed):Vector3.zero;
   }else{
      if(wasContact){if(averageVelocity.magnitude>velocityLimit)velocity=Vector3.ClampMagnitude(averageVelocity*jumpMultiplier,maxThrowSpeed);}
      if(Grounded()&&velocity.y<=0){velocity.y=0;velocity.x=Mathf.MoveTowards(velocity.x,0,dt*7);velocity.z=Mathf.MoveTowards(velocity.z,0,dt*7);}
      else velocity.y=Mathf.Max(-8,velocity.y-gravity*dt);
      CollisionFlags f=MoveRig(velocity*dt);if((f&CollisionFlags.Above)!=0&&velocity.y>0)velocity.y=0;
      if(((f&CollisionFlags.Below)!=0||Grounded())&&velocity.y<0)velocity.y=0;
      if(!wasContact){averageVelocity=Vector3.zero;velocityCount=0;velocityIndex=0;}
   }
   // Official final hand pass, adapted for release hysteresis and distinct raw/visual poses.
   Finalize(left,leftTarget,leftRawTarget,lv,lp,lr,contacts<2);Finalize(right,rightTarget,rightRawTarget,rv,rp,rr,contacts<2);
   wasContact=left.contact||right.contact;previousHead=eyes.transform.position;headValid=true;
 }
 void Prepare(Hand h,bool valid,Vector3 local,Quaternion rot,float dt){
   h.rearm=Mathf.Max(0,h.rearm-dt);
   if(!valid){Release(h,.10f);h.tracked=false;return;}
   h.rawLocal=local;h.rawWorld=RawWorld(local);h.rotation=transform.rotation*rot;
 }
 void StoreVelocity(Vector3 v){
   velocityHistory[velocityIndex]=v;velocityIndex=(velocityIndex+1)%velocityHistory.Length;velocityCount=Mathf.Min(velocityHistory.Length,velocityCount+1);
   averageVelocity=Vector3.zero;float sum=0;
   for(int i=0;i<velocityCount;i++){float w=velocityCount-i;averageVelocity+=velocityHistory[(velocityIndex-1-i+velocityHistory.Length)%velocityHistory.Length]*w;sum+=w;}
   if(sum>0)averageVelocity/=sum;
 }
 Vector3 Solve(Hand h,bool valid,Vector3 desired,bool twoHands,float dt){
   if(!valid||h.holding){Release(h,.06f);return Vector3.zero;}
   if(!h.tracked){h.tracked=true;h.lastLocal=h.rawLocal;h.solved=desired;return Vector3.zero;}
   Vector3 rawMotion=transform.TransformVector(h.rawLocal-h.lastLocal);
   if(h.contact){
      float separation=Vector3.Dot(desired-h.anchor,h.normal),outward=Vector3.Dot(rawMotion,h.normal);
      if(!Surface(h.surface)||separation>releaseDistance||(outward>.006f&&separation>.006f)||(desired-h.anchor).magnitude>unStickDistance){
         Release(h,.085f);
      } else {
         // A tiny plane slide prevents rigid both-hand lock, while a planted single hand grips well.
         Vector3 slide=Vector3.ProjectOnPlane(desired-h.anchor,h.normal)*(twoHands?defaultSlideFactor:.001f);
         h.anchor+=slide;
         return h.anchor-desired;
      }
   }
   Vector3 move=desired-h.solved;
   if(h.rearm>0||move.sqrMagnitude<.00000004f)return Vector3.zero;
   bool hit=IterativeCollisionSphereCast(h.solved,handRadius,move,defaultPrecision,out Vector3 anchor,out RaycastHit info,!twoHands);
   Vector3 normal=hit?info.normal:Vector3.zero;Collider surface=hit?info.collider:null;
   if(!hit&&TryOverlap(desired,handRadius,out anchor,out normal,out surface))hit=true;
   if(!hit||!Surface(surface))return Vector3.zero;
   // No re-grab while pushing AWAY from surface, even if raw history and rig motion disagree.
   if(Vector3.Dot(rawMotion,normal)>.002f||Vector3.Dot(move,normal)>-.0005f)return Vector3.zero;
   h.anchor=anchor;h.normal=normal;h.surface=surface;h.contact=true;h.rearm=0;
   HandContact?.Invoke(anchor-normal*handRadius,surface);
   if(contactHaptics){var device=InputDevices.GetDeviceAtXRNode(h==left?XRNode.LeftHand:XRNode.RightHand);if(device.isValid&&device.TryGetHapticCapabilities(out var capabilities)&&capabilities.supportsImpulse)device.SendHapticImpulse(0,contactHapticAmplitude,contactHapticDuration);}
   return anchor-desired;
 }
 void Finalize(Hand h,Transform marker,Transform rawMarker,bool valid,Vector3 local,Quaternion rot,bool singleHand){
   if(!valid)return;
   Vector3 desired=Target(local);h.rawWorld=RawWorld(local);h.rotation=transform.rotation*rot;
   if(h.holding)h.solved=h.rawWorld;
   else if(h.contact){
      float gap=Vector3.Dot(desired-h.anchor,h.normal);
      if(gap>releaseDistance||(desired-h.anchor).magnitude>unStickDistance){Release(h,.085f);h.solved=desired;}
      else h.solved=h.anchor;
   }else {
      // Collision clipping for appearance only: never create support/re-grab here.
      Vector3 movement=desired-h.solved;
      if(Vector3.Dot(movement,h.normal)>0&&h.rearm>0)h.solved=desired;
      else if(IterativeCollisionSphereCast(h.solved,handRadius,movement,defaultPrecision,out Vector3 clipped,out _,singleHand))h.solved=clipped;
      else h.solved=desired;
   }
   if(marker)marker.SetPositionAndRotation(h.solved,h.rotation);
   if(rawMarker)rawMarker.SetPositionAndRotation(h.rawWorld,h.rotation);h.lastLocal=h.rawLocal;h.tracked=true;
 }
 // Call the compiled, attributed collision core extracted from official Player.cs.
 bool IterativeCollisionSphereCast(Vector3 start,float radius,Vector3 movement,float precision,out Vector3 end,out RaycastHit hit,bool singleHand){
   return AdaptedCollisionCore.IterativeCollisionSphereCast(start,radius,movement,precision,out end,out hit,singleHand,defaultSlideFactor,Cast);
 }
 bool Cast(Vector3 start,float radius,Vector3 dir,float distance,out RaycastHit hit){
   hit=default;if(distance<=0||dir.sqrMagnitude<.00001f)return false;
   int n=radius>.0001f?Physics.SphereCastNonAlloc(start,radius,dir,hits,distance,CollisionMask,QueryTriggerInteraction.Ignore):
       Physics.RaycastNonAlloc(start,dir,hits,distance,CollisionMask,QueryTriggerInteraction.Ignore);
   float best=float.PositiveInfinity;for(int i=0;i<n;i++){var h=hits[i];if(h.distance<best&&Surface(h.collider)&&h.normal.sqrMagnitude>.1f){best=h.distance;hit=h;}}
   return !float.IsPositiveInfinity(best);
 }
 bool TryOverlap(Vector3 desired,float radius,out Vector3 anchor,out Vector3 normal,out Collider surface){
   anchor=desired;normal=Vector3.zero;surface=null;if(!probe)return false;
   probe.radius=radius;int n=Physics.OverlapSphereNonAlloc(desired,radius,overlaps,CollisionMask,QueryTriggerInteraction.Ignore);float best=0;
   for(int i=0;i<n;i++){
      Collider c=overlaps[i];if(!Surface(c))continue;
      if(Physics.ComputePenetration(probe,desired,Quaternion.identity,c,c.transform.position,c.transform.rotation,out Vector3 dir,out float penetration)&&penetration>best){
         best=penetration;normal=dir;surface=c;anchor=desired+dir*(penetration+.002f);
      }
   }
   return surface&&best>0;
 }
 void FitBody(Vector3 h){body.radius=headRadius;body.height=headRadius*2.01f;body.center=h;}
 bool TryGround(float downward,out float height){
   Vector3 h=eyes.transform.localPosition;Vector3 foot=transform.TransformPoint(new Vector3(h.x,0,h.z));Vector3 start=foot+Vector3.up*.20f;
   int n=Physics.RaycastNonAlloc(start,Vector3.down,groundHits,.32f+Mathf.Max(0,downward),CollisionMask,QueryTriggerInteraction.Ignore);
   height=float.NegativeInfinity;for(int i=0;i<n;i++){var hit=groundHits[i];if(!Surface(hit.collider)||hit.normal.y<.65f||hit.point.y>foot.y+.07f)continue;height=Mathf.Max(height,hit.point.y);}
   return !float.IsNegativeInfinity(height);
 }
 public bool Grounded()=>TryGround(0,out float y)&&transform.position.y-y<=.075f;
 CollisionFlags MoveRig(Vector3 displacement){
   if(displacement.y<0&&TryGround(-displacement.y,out float floor)){
      float allowed=floor+.025f-transform.position.y;displacement.y=Mathf.Min(0,Mathf.Max(displacement.y,allowed));
   }
   return body.Move(displacement);
 }
 void Desktop(float dt){
   Vector2 move=Vector2.zero,mouse=Vector2.zero;bool crouch=false,jump=false,look=false;
#if ENABLE_INPUT_SYSTEM
   var k=Keyboard.current;var m=Mouse.current;
   if(k!=null){move.x=(k.dKey.isPressed?1:0)-(k.aKey.isPressed?1:0);move.y=(k.wKey.isPressed?1:0)-(k.sKey.isPressed?1:0);jump=k.spaceKey.wasPressedThisFrame;crouch=k.leftCtrlKey.isPressed;}
   if(m!=null){look=m.rightButton.isPressed;mouse=m.delta.ReadValue()*.11f;}
#elif ENABLE_LEGACY_INPUT_MANAGER
   move=new Vector2(Input.GetAxisRaw("Horizontal"),Input.GetAxisRaw("Vertical"));look=Input.GetMouseButton(1);mouse=new Vector2(Input.GetAxis("Mouse X"),Input.GetAxis("Mouse Y"))*3;jump=Input.GetKeyDown(KeyCode.Space);crouch=Input.GetKey(KeyCode.LeftControl);
#endif
   eyes.transform.localPosition=new Vector3(0,(crouch?.95f:1.65f),0);
   if(look){transform.Rotate(0,mouse.x,0);float currentPitch=eyes.transform.localEulerAngles.x;if(currentPitch>180)currentPitch-=360;pitch=Mathf.Clamp(currentPitch-mouse.y,-78,78);eyes.transform.localRotation=Quaternion.Euler(pitch,0,0);}
   if(!sceneHandTesting&&!look)eyes.transform.localRotation=Quaternion.Euler(pitch,0,0);
   FitBody(eyes.transform.localPosition);
   if(Grounded()&&velocity.y<0)velocity.y=0;else velocity.y=Mathf.Max(-8,velocity.y-gravity*dt);
   if(jump&&Grounded())velocity.y=3.7f;
   MoveRig((transform.TransformDirection(Vector3.ClampMagnitude(new Vector3(move.x,0,move.y),1))*2.6f+Vector3.up*velocity.y)*dt);
   if(!sceneHandTesting){
     if(leftTarget)leftTarget.SetPositionAndRotation(eyes.transform.TransformPoint(new Vector3(-.32f,-.43f,.53f)),eyes.transform.rotation);
     if(rightTarget)rightTarget.SetPositionAndRotation(eyes.transform.TransformPoint(new Vector3(.32f,-.43f,.53f)),eyes.transform.rotation);
     if(leftRawTarget)leftRawTarget.SetPositionAndRotation(eyes.transform.TransformPoint(new Vector3(-.32f,-.43f,.53f)),eyes.transform.rotation);
     if(rightRawTarget)rightRawTarget.SetPositionAndRotation(eyes.transform.TransformPoint(new Vector3(.32f,-.43f,.53f)),eyes.transform.rotation);
   }
 }
#if UNITY_EDITOR
 public Vector3 EditorProbeMove(Vector3 displacement){Vector3 before=transform.position;MoveRig(displacement);return transform.position-before;}
 public bool EditorProbeHand(Vector3 from,Vector3 to,out Vector3 push){Hand h=new Hand{tracked=true,solved=from,rawLocal=transform.InverseTransformPoint(to),lastLocal=transform.InverseTransformPoint(from)};push=Solve(h,true,to,false,.016f);return h.contact;}
 public void EditorStartVR(float standingEyeHeight){
   editorSimulating=true;wasXR=true;ResetTracking();RefreshIgnored();
 }
 public void EditorStepVR(Vector3 head,Vector3 l,bool lv,Vector3 r,bool rv,float dt=.01666667f){
   if(!editorSimulating)EditorStartVR(head.y);
   VRFrame(head,Quaternion.identity,l,Quaternion.identity,lv,r,Quaternion.identity,rv,Mathf.Clamp(dt,.001f,.05f),true);

 }
 public void EditorStepVR(Vector3 head,Quaternion headRotation,Vector3 l,Quaternion leftRotation,bool lv,Vector3 r,Quaternion rightRotation,bool rv,float dt=.01666667f){
   if(!editorSimulating)EditorStartVR(head.y);
   VRFrame(head,headRotation,l,leftRotation,lv,r,rightRotation,rv,Mathf.Clamp(dt,.001f,.05f),true);

 }
 public void EditorStopVR(){editorSimulating=false;wasXR=false;ResetTracking();}
#endif
 void OnDestroy(){if(probe)Destroy(probe.gameObject);}
 public void TeleportTo(Vector3 worldPosition,Quaternion worldRotation){
   if(!body)body=GetComponent<CharacterController>();
   Vector3 headOffset=eyes?eyes.transform.localPosition:Vector3.zero;headOffset.y=0;
   body.enabled=false;transform.SetPositionAndRotation(worldPosition-worldRotation*headOffset,worldRotation);body.enabled=true;
   spawn=transform.position;ResetTracking();RefreshIgnored();Physics.SyncTransforms();
 }
}
}
