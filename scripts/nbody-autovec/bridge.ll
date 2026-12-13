; The native caller passes a pinned payload, never a managed object header.
; Recreate the 32-bit array layout used by NativeAOT-LLVM in a local buffer.
; The extracted method uses its shadow stack argument only on the throw path.
; Record that failure in a local byte and discard the scratch copy on error.
@RhpExceptionThrown = internal constant i32 1
define internal void @S_P_CoreLib_Internal_Runtime_CompilerHelpers_ThrowHelpers__ThrowNullReferenceException(ptr %error) alwaysinline {
  store i8 1, ptr %error
  ret void
}

declare double @llvm.sqrt.f64(double)
declare void @llvm.memcpy.p0.p0.i64(ptr, ptr, i64, i1)

define i32 @auto_vec(ptr %data, i32 %count, i32 %stride, i32 %steps) {
  %sameLength = icmp eq i32 %count, COUNT
  %sameStride = icmp eq i32 %stride, STRIDE
  %valid = and i1 %sameLength, %sameStride
  br i1 %valid, label %run, label %fallback

run:
  %header = alloca [TOTAL x i8], align 16
  %flag = alloca i8
  store i8 0, ptr %flag
  %len = getelementptr inbounds i8, ptr %header, i64 4
  store i32 COUNT, ptr %len, align 4
  %arr = getelementptr inbounds i8, ptr %header, i64 8
  call void @llvm.memcpy.p0.p0.i64(ptr %arr, ptr %data, i64 BYTES, i1 false)
  call void @kernel(ptr %flag, ptr %header, i32 %steps)
  %err = load i8, ptr %flag
  %ok = icmp eq i8 %err, 0
  br i1 %ok, label %done, label %fallback

done:
  call void @llvm.memcpy.p0.p0.i64(ptr %data, ptr %arr, i64 BYTES, i1 false)
  ret i32 1

fallback:
  ret i32 0
}
