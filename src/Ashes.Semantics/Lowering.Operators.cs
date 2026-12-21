using System.Diagnostics;
using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{

    /// <summary>
    /// Emits a bitmask AND so that <paramref name="valueTemp"/> wraps to <paramref name="bits"/> bits.
    /// For u64 (bits == 64) no masking is needed since i64 already wraps in two's complement.
    /// </summary>
    private int EmitUIntMask(int valueTemp, int bits)
    {
        if (bits == 64)
        {
            return valueTemp;
        }

        long mask = (1L << bits) - 1L;
        int maskTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(maskTemp, mask));
        int resultTemp = NewTemp();
        Emit(new IrInst.AndInt(resultTemp, valueTemp, maskTemp));
        return resultTemp;
    }

    private (int, TypeRef) LowerAdd(
        Expr.Add add,
        LoweredValueRequest request)
    {
        using var diagnosticSpan = PushDiagnosticSpan(add);
        var (leftTemp, leftType, rightTemp, rightType) = LowerAddOperands(add);

        var leftPruned = Prune(leftType);
        var rightPruned = Prune(rightType);

        if (RecordMappedBinaryTrait("Add", "add", leftTemp, rightTemp, leftType, rightType, false, GetSpan(add)) is { } traitAdd)
        {
            return traitAdd;
        }

        var (affineResvStart, affineResvEnd) = ResolveAffineAppendReservation(add);

        (leftPruned, rightPruned) = ResolveAddOperandTypes(leftPruned, rightPruned);

        return LowerResolvedAdd(
            add,
            request,
            leftTemp,
            rightTemp,
            leftPruned,
            rightPruned,
            affineResvStart,
            affineResvEnd);
    }

    private (int, TypeRef) LowerResolvedAdd(
        Expr.Add add,
        LoweredValueRequest request,
        int leftTemp,
        int rightTemp,
        TypeRef leftPruned,
        TypeRef rightPruned,
        int affineResvStart,
        int affineResvEnd)
    {

        if (leftPruned is TypeRef.TInt && rightPruned is TypeRef.TInt)
        {
            int target = NewTemp();
            Emit(new IrInst.AddInt(target, leftTemp, rightTemp));
            return (target, new TypeRef.TInt());
        }

        if (leftPruned is TypeRef.TUInt luint && rightPruned is TypeRef.TUInt ruint)
        {
            return LowerUIntAdd(add, leftTemp, rightTemp, luint, ruint);
        }

        if (leftPruned is TypeRef.TFloat && rightPruned is TypeRef.TFloat)
        {
            int target = NewTemp();
            Emit(new IrInst.AddFloat(target, leftTemp, rightTemp));
            return (target, new TypeRef.TFloat());
        }

        if (leftPruned is TypeRef.TBigInt && rightPruned is TypeRef.TBigInt)
        {
            return LowerBigIntAdd(leftTemp, rightTemp, request);
        }

        if (leftPruned is TypeRef.TStr && rightPruned is TypeRef.TStr)
        {
            return LowerStringAdd(
                leftTemp,
                rightTemp,
                affineResvStart,
                affineResvEnd,
                request);
        }

        return ReportInvalidAdd(add, leftPruned, rightPruned);
    }

    private (int Temp, TypeRef Type) ReportInvalidAdd(
        Expr.Add add,
        TypeRef leftType,
        TypeRef rightType)
    {
        var addTypes = PrettyPair(leftType, rightType);
        ReportDiagnostic(GetSpan(add), $"'+' requires Int+Int, Float+Float, or Str+Str, got {addTypes.Left} and {addTypes.Right}.", DiagnosticCodes.TypeMismatch);
        int errorTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(errorTemp, 0));
        return (errorTemp, new TypeRef.TInt());
    }

    private (int Temp, TypeRef Type) LowerBigIntAdd(
        int leftTemp,
        int rightTemp,
        LoweredValueRequest request)
    {
        int target = NewTemp();
        Emit(new IrInst.BigIntBinary(
            target,
            leftTemp,
            rightTemp,
            "add",
            request.EmitsRuntime(LoweredValueRuntimeRepresentation.BigInt)));
        ReleaseConsumedBigIntOperands(leftTemp, rightTemp);
        return (target, new TypeRef.TBigInt());
    }

    private (int LeftTemp, TypeRef LeftType, int RightTemp, TypeRef RightType) LowerAddOperands(Expr.Add add)
    {
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        var (leftTemp, leftType) = LowerExpr(add.Left);
        var (rightTemp, rightType) = LowerExpr(add.Right);
        return (leftTemp, leftType, rightTemp, rightType);
    }

    // Whether this add is an armed affine-accumulator append: the left operand's chain leaf is
    // the accumulator param the TCO back-edge armed (see _affineAppendCtx). Resolving to Str
    // then grows the accumulator's reservation (ConcatStrTip) instead of copying.
    private (int Start, int End) ResolveAffineAppendReservation(Expr.Add add)
    {
        if (_affineAppendCtx is not { } armedCtx)
        {
            return (-1, -1);
        }

        var armedLeaf = add.Left;
        while (armedLeaf is Expr.Add armedAdd)
        {
            armedLeaf = armedAdd.Left;
        }

        if (armedLeaf is Expr.Var armedVar
            && string.Equals(armedVar.Name, armedCtx.Name, StringComparison.Ordinal)
            && Lookup(armedVar.Name) is Binding.Local armedLocal
            && armedLocal.Slot == armedCtx.Slot)
        {
            return (armedCtx.ResvStart, armedCtx.ResvEnd);
        }

        return (-1, -1);
    }

    // A string read out of a local some owner releases (a `let` binding, or the owned slot a call's
    // result is kept in) stays with that owner, which a later read of it still needs: only an
    // operand no owner holds (a call's result) is the comparison's to release.
    private void ReleaseUnboundStringOperand(int operandTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_STRCOMPARELOCAL") is null && ReadsOwnedLocal(operandTemp))
        {
            return;
        }

        ReleaseFreshComparisonOperand(operandTemp, new TypeRef.TStr());
    }

    // A read, through borrows, of a local some owner releases: a binding's tracked owned value, or
    // the owned slot a call's result of the contract's types is kept in.
    private bool ReadsOwnedLocal(int temp)
    {
        while (DefinitionOf(temp) is IrInst.Borrow borrow)
        {
            temp = borrow.SourceTemp;
        }

        return DefinitionOf(temp) is IrInst.LoadLocal load
            && (_generalRcOwnedSlots.Any(owned => owned.Slot == load.Slot)
                || _ownershipScopes.Any(scope => scope.Values.Any(owned => owned.Slot == load.Slot && !owned.IsDropped && OwnedInCurrentFrame(owned))));
    }

    // Local slots are numbered per frame, so an owner of an enclosing function's frame with the same
    // slot number says nothing about this function's slot (a module's top-level owners enclose
    // every function lowered after them).
    private bool OwnedInCurrentFrame(OwnershipInfo owned)
        => Environment.GetEnvironmentVariable("GRC_NO_STRCOMPAREFRAMEOWNER") is not null
            || owned.FrameDepth == _lambdaDepth;

    // Resolve type variables: prefer the other side's concrete type, defaulting to Int
    private (TypeRef Left, TypeRef Right) ResolveAddOperandTypes(TypeRef leftPruned, TypeRef rightPruned)
    {
        if (leftPruned is TypeRef.TVar)
        {
            TypeRef resolved = rightPruned switch
            {
                TypeRef.TStr => new TypeRef.TStr(),
                TypeRef.TFloat => new TypeRef.TFloat(),
                TypeRef.TBigInt => new TypeRef.TBigInt(),
                TypeRef.TUInt u => (TypeRef)new TypeRef.TUInt(u.Bits),
                _ => new TypeRef.TInt()
            };
            Unify(leftPruned, resolved);
            leftPruned = resolved;
        }
        if (rightPruned is TypeRef.TVar)
        {
            TypeRef resolved = leftPruned switch
            {
                TypeRef.TStr => new TypeRef.TStr(),
                TypeRef.TFloat => new TypeRef.TFloat(),
                TypeRef.TBigInt => new TypeRef.TBigInt(),
                TypeRef.TUInt u => (TypeRef)new TypeRef.TUInt(u.Bits),
                _ => new TypeRef.TInt()
            };
            Unify(rightPruned, resolved);
            rightPruned = resolved;
        }

        return (leftPruned, rightPruned);
    }

    private (int, TypeRef) LowerUIntAdd(Expr.Add add, int leftTemp, int rightTemp, TypeRef.TUInt luint, TypeRef.TUInt ruint)
    {
        if (luint.Bits != ruint.Bits)
        {
            var addUintTypes = PrettyPair(luint, ruint);
            ReportDiagnostic(GetSpan(add), $"'+' requires matching unsigned widths, got {addUintTypes.Left} and {addUintTypes.Right}.", DiagnosticCodes.TypeMismatch);
            return CreateIntErrorFallback();
        }
        int raw = NewTemp();
        Emit(new IrInst.AddInt(raw, leftTemp, rightTemp));
        int wrapped = EmitUIntMask(raw, luint.Bits);
        return (wrapped, luint);
    }

    private (int, TypeRef) LowerStringAdd(
        int leftTemp,
        int rightTemp,
        int affineResvStart,
        int affineResvEnd,
        LoweredValueRequest request)
    {
        _usesConcatStr = true;
        int target = NewTemp();

        // Affine accumulator append (armed by the TCO back-edge for the accumulator's own
        // tail-call argument): the accumulator is uniquely owned above the loop-entry
        // watermark, so the append can grow it in place at the arena tip — the runtime checks
        // (and the plain-concat fallback) live in the ConcatStrTip emitter. Fires on every
        // step of a left-nested chain (`acc + r1 + r2`): each step's left VALUE is the same
        // uniquely-owned accumulator (extended in place, or a fresh tip copy after a fallback).
        if (affineResvStart >= 0)
        {
            bool runtimeManaged = IsRuntimeManagedResultTemp(leftTemp);
            Emit(new IrInst.ConcatStrTip(
                target,
                leftTemp,
                rightTemp,
                affineResvStart,
                affineResvEnd,
                runtimeManaged));
            if (runtimeManaged)
            {
                MarkRuntimeManagedTemp(target);
            }

            // Both paths copy the appended bytes, so a newly produced right operand (a perform's
            // result normalized onto the heap) is dead once the append completes.
            if (rightTemp != leftTemp && Environment.GetEnvironmentVariable("GRC_NO_TIPRIGHTRELEASE") is null)
            {
                ReleaseConsumedOwnedOperand(rightTemp);
            }

            return (target, new TypeRef.TStr());
        }

        Emit(new IrInst.ConcatStr(
            target,
            leftTemp,
            rightTemp,
            request.EmitsRuntime(LoweredValueRuntimeRepresentation.String)));
        ReleaseConsumedOwnedOperand(leftTemp);
        if (rightTemp != leftTemp)
        {
            ReleaseConsumedOwnedOperand(rightTemp);
        }

        return (target, new TypeRef.TStr());
    }

    /// <summary>
    /// Releases an operand whose ownership ends at the consuming read: a concatenation operand (the
    /// result is a fresh allocation the operands' bytes were copied into), or a read-only builtin's
    /// argument (byte-length, print, write — the value is fully read and nothing retains it). An
    /// operand nothing else owns is dead the moment the read completes.
    /// </summary>
    /// <remarks>
    /// Only a newly produced reference-counted operand is released. A borrowed one names a value some
    /// live binding still owns and will drop itself — releasing it here would free memory still in
    /// use, which is the opposite and worse failure. The two are already distinguishable without new
    /// analysis: a call result reaching the consumer directly records
    /// <see cref="LoweredTempOwnershipKind.NewlyProduced"/>, while the same value read back out of a
    /// <c>let</c> records <see cref="LoweredTempOwnershipKind.Borrowed"/>. A string literal has no
    /// runtime-RC fact at all and is likewise left alone.
    ///
    /// The operand's fact becomes <see cref="LoweredTempOwnershipKind.Transferred"/> so a later
    /// consumer of the same temp cannot release it a second time. The affine
    /// <see cref="IrInst.ConcatStrTip"/> path above releases only its right operand this way: it
    /// extends its accumulator in place and its own fallback already releases the reference it
    /// replaces.
    /// </remarks>
    private void ReleaseConsumedOwnedOperand(int operandTemp, string typeName = "String")
    {
        if (_tempOwnershipFacts.GetValueOrDefault(operandTemp) is not
            {
                Representation: LoweredTempRepresentation.RuntimeRc,
                Ownership: LoweredTempOwnershipKind.NewlyProduced,
            } consumed)
        {
            return;
        }

        Emit(new IrInst.RcDrop(operandTemp, typeName, RuntimeManaged: true));
        _tempOwnershipFacts[operandTemp] = consumed with
        {
            Ownership = LoweredTempOwnershipKind.Transferred,
        };
    }

    /// <summary>
    /// Releases a Bytes operand whose ownership ends at a reading builtin: a length, element or
    /// integer read, a search, a comparison, a hash, a copied-out text, or a copyRange source. The
    /// builtin keeps no reference to the buffer, so a newly produced one nothing owns is dead once
    /// the read completes; a borrowed one is left to its owner.
    /// </summary>
    private void ReleaseConsumedOwnedBytesOperand(int operandTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_BYTESREADRELEASE") is not null)
        {
            return;
        }

        ReleaseConsumedOwnedOperand(operandTemp, "Bytes");
    }

    private (int, TypeRef) LowerSubtract(Expr.Subtract sub)
    {
        using var diagnosticSpan = PushDiagnosticSpan(sub);
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        var (leftTemp, leftType) = LowerExpr(sub.Left);
        var (rightTemp, rightType) = LowerExpr(sub.Right);

        string subtractTrait = sub.Left is Expr.IntLit { Value: 0 } ? "Negate" : "Subtract";
        if (string.Equals(subtractTrait, "Negate", StringComparison.Ordinal))
        {
            if (RecordMappedUnaryTrait(subtractTrait, "negate", rightTemp, rightType, GetSpan(sub)) is { } traitNegate)
            {
                return traitNegate;
            }
        }
        else if (RecordMappedBinaryTrait(subtractTrait, "subtract", leftTemp, rightTemp, leftType, rightType, false, GetSpan(sub)) is { } traitSubtract)
        {
            return traitSubtract;
        }

        // Unary negation `-x` desugars to `0 - x`; the synthesized 0 is an Int literal, which would
        // force the subtraction to Int and reject `-floatVar`. A literal 0 is the identity of every
        // numeric type (0 == 0.0 == 0N == 0u), so when the other operand is a concrete Float/BigInt/UInt
        // re-lower the 0 as that type's zero. (The literal-Int lowering above becomes dead and is elided.)
        if (sub.Left is Expr.IntLit { Value: 0 } && Prune(leftType) is TypeRef.TInt)
        {
            Expr? coercedZero = Prune(rightType) switch
            {
                TypeRef.TFloat => new Expr.FloatLit(0.0),
                TypeRef.TBigInt => new Expr.BigIntLit("0"),
                TypeRef.TUInt u => new Expr.UIntLit(0, u.Bits),
                _ => null,
            };
            if (coercedZero is not null)
            {
                (leftTemp, leftType) = LowerExpr(coercedZero);
            }
        }

        return LowerNumericBinaryOp(sub, leftTemp, leftType, rightTemp, rightType, (target, left, right) => new IrInst.SubInt(target, left, right), (target, left, right) => new IrInst.SubFloat(target, left, right), "'-'", bigIntOp: "sub");
    }

    private (int, TypeRef) LowerMultiply(Expr.Multiply mul)
    {
        using var diagnosticSpan = PushDiagnosticSpan(mul);
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        var (leftTemp, leftType) = LowerExpr(mul.Left);
        var (rightTemp, rightType) = LowerExpr(mul.Right);

        if (RecordMappedBinaryTrait("Multiply", "multiply", leftTemp, rightTemp, leftType, rightType, false, GetSpan(mul)) is { } traitMultiply)
        {
            return traitMultiply;
        }

        return LowerNumericBinaryOp(mul, leftTemp, leftType, rightTemp, rightType, (target, left, right) => new IrInst.MulInt(target, left, right), (target, left, right) => new IrInst.MulFloat(target, left, right), "'*'", bigIntOp: "mul");
    }

    private (int, TypeRef) LowerDivide(Expr.Divide div)
    {
        using var diagnosticSpan = PushDiagnosticSpan(div);
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        var (leftTemp, leftType) = LowerExpr(div.Left);
        var (rightTemp, rightType) = LowerExpr(div.Right);

        if (RecordMappedBinaryTrait("Divide", "divide", leftTemp, rightTemp, leftType, rightType, false, GetSpan(div)) is { } traitDivide)
        {
            return traitDivide;
        }

        return LowerNumericBinaryOp(div, leftTemp, leftType, rightTemp, rightType, (target, left, right) => new IrInst.DivInt(target, left, right), (target, left, right) => new IrInst.DivFloat(target, left, right), "'/'", (target, left, right) => new IrInst.DivUInt(target, left, right), bigIntOp: "div");
    }

    // Modulo (remainder). Int/UInt reuse existing division: a % b = a - (a / b) * b (truncated,
    // so the remainder's sign follows the dividend, matching C `%`). BigInt uses the mod helper.
    private (int, TypeRef) LowerModulo(Expr.Modulo mod)
    {
        using var diagnosticSpan = PushDiagnosticSpan(mod);
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        var (leftTemp, leftType) = LowerExpr(mod.Left);
        var (rightTemp, rightType) = LowerExpr(mod.Right);
        if (RecordMappedBinaryTrait("Remainder", "remainder", leftTemp, rightTemp, leftType, rightType, false, GetSpan(mod)) is { } traitRemainder)
        {
            return traitRemainder;
        }
        var (resolvedLeft, resolvedRight) = ResolveNumericOperandTypes(leftType, rightType);

        if (resolvedLeft is TypeRef.TBigInt && resolvedRight is TypeRef.TBigInt)
        {
            int target = NewTemp();
            Emit(new IrInst.BigIntBinary(target, leftTemp, rightTemp, "mod"));
            ReleaseConsumedBigIntOperands(leftTemp, rightTemp);
            return (target, new TypeRef.TBigInt());
        }

        if (resolvedLeft is TypeRef.TInt && resolvedRight is TypeRef.TInt)
        {
            return (EmitRemainder(leftTemp, rightTemp, isUnsigned: false), new TypeRef.TInt());
        }

        if (resolvedLeft is TypeRef.TUInt luint && resolvedRight is TypeRef.TUInt ruint)
        {
            if (luint.Bits != ruint.Bits)
            {
                var widths = PrettyPair(resolvedLeft, resolvedRight);
                ReportDiagnostic(GetSpan(mod), $"'%' requires matching unsigned widths, got {widths.Left} and {widths.Right}.", DiagnosticCodes.TypeMismatch);
                return CreateIntErrorFallback();
            }
            int raw = EmitRemainder(leftTemp, rightTemp, isUnsigned: true);
            return (EmitUIntMask(raw, luint.Bits), luint);
        }

        var types = PrettyPair(resolvedLeft, resolvedRight);
        ReportDiagnostic(GetSpan(mod), $"'%' requires Int%Int, unsigned%unsigned, or BigInt%BigInt, got {types.Left} and {types.Right}.", DiagnosticCodes.TypeMismatch);
        return CreateIntErrorFallback();
    }

    private int EmitRemainder(int leftTemp, int rightTemp, bool isUnsigned)
    {
        int quotient = NewTemp();
        Emit(isUnsigned ? new IrInst.DivUInt(quotient, leftTemp, rightTemp) : new IrInst.DivInt(quotient, leftTemp, rightTemp));
        int product = NewTemp();
        Emit(new IrInst.MulInt(product, quotient, rightTemp));
        int remainder = NewTemp();
        Emit(new IrInst.SubInt(remainder, leftTemp, product));
        return remainder;
    }

    private (int, TypeRef) LowerBitwiseAnd(Expr.BitwiseAnd bitAnd)
    {
        using var diagnosticSpan = PushDiagnosticSpan(bitAnd);
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        var (leftTemp, leftType) = LowerExpr(bitAnd.Left);
        var (rightTemp, rightType) = LowerExpr(bitAnd.Right);

        if (RecordMappedBinaryTrait("BitAnd", "bitAnd", leftTemp, rightTemp, leftType, rightType, false, GetSpan(bitAnd)) is { } traitBitAnd)
        {
            return traitBitAnd;
        }

        return LowerIntBinaryOp(bitAnd, leftTemp, leftType, rightTemp, rightType, (target, left, right) => new IrInst.AndInt(target, left, right), "'&'");
    }

    private (int, TypeRef) LowerBitwiseOr(Expr.BitwiseOr bitOr)
    {
        using var diagnosticSpan = PushDiagnosticSpan(bitOr);
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        var (leftTemp, leftType) = LowerExpr(bitOr.Left);
        var (rightTemp, rightType) = LowerExpr(bitOr.Right);

        if (RecordMappedBinaryTrait("BitOr", "bitOr", leftTemp, rightTemp, leftType, rightType, false, GetSpan(bitOr)) is { } traitBitOr)
        {
            return traitBitOr;
        }

        return LowerIntBinaryOp(bitOr, leftTemp, leftType, rightTemp, rightType, (target, left, right) => new IrInst.OrInt(target, left, right), "'|'");
    }

    private (int, TypeRef) LowerBitwiseXor(Expr.BitwiseXor bitXor)
    {
        using var diagnosticSpan = PushDiagnosticSpan(bitXor);
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        var (leftTemp, leftType) = LowerExpr(bitXor.Left);
        var (rightTemp, rightType) = LowerExpr(bitXor.Right);

        if (RecordMappedBinaryTrait("BitXor", "bitXor", leftTemp, rightTemp, leftType, rightType, false, GetSpan(bitXor)) is { } traitBitXor)
        {
            return traitBitXor;
        }

        return LowerIntBinaryOp(bitXor, leftTemp, leftType, rightTemp, rightType, (target, left, right) => new IrInst.XorInt(target, left, right), "'^'");
    }

    private (int, TypeRef) LowerShiftLeft(Expr.ShiftLeft shiftLeft)
    {
        using var diagnosticSpan = PushDiagnosticSpan(shiftLeft);
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        var (leftTemp, leftType) = LowerExpr(shiftLeft.Left);
        var (rightTemp, rightType) = LowerExpr(shiftLeft.Right);

        if (RecordMappedBinaryTrait("ShiftLeft", "shiftLeft", leftTemp, rightTemp, leftType, rightType, false, GetSpan(shiftLeft)) is { } traitShiftLeft)
        {
            return traitShiftLeft;
        }

        return LowerIntBinaryOp(shiftLeft, leftTemp, leftType, rightTemp, rightType, (target, left, right) => new IrInst.ShlInt(target, left, right), "'<<'");
    }

    private (int, TypeRef) LowerShiftRight(Expr.ShiftRight shiftRight)
    {
        using var diagnosticSpan = PushDiagnosticSpan(shiftRight);
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        var (leftTemp, leftType) = LowerExpr(shiftRight.Left);
        var (rightTemp, rightType) = LowerExpr(shiftRight.Right);

        if (RecordMappedBinaryTrait("ShiftRight", "shiftRight", leftTemp, rightTemp, leftType, rightType, false, GetSpan(shiftRight)) is { } traitShiftRight)
        {
            return traitShiftRight;
        }

        return LowerIntBinaryOp(shiftRight, leftTemp, leftType, rightTemp, rightType, (target, left, right) => new IrInst.ShrInt(target, left, right), "'>>'");
    }

    private (int, TypeRef) LowerBitwiseNot(Expr.BitwiseNot bitwiseNot)
    {
        using var diagnosticSpan = PushDiagnosticSpan(bitwiseNot);
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        var (operandTemp, operandType) = LowerExpr(bitwiseNot.Operand);
        if (RecordMappedUnaryTrait("BitwiseNot", "bitwiseNot", operandTemp, operandType, GetSpan(bitwiseNot)) is { } traitBitwiseNot)
        {
            return traitBitwiseNot;
        }
        var prunedOperandType = Prune(operandType);
        if (prunedOperandType is TypeRef.TVar)
        {
            Unify(prunedOperandType, new TypeRef.TInt());
            prunedOperandType = new TypeRef.TInt();
        }

        if (prunedOperandType is TypeRef.TUInt uintType)
        {
            // ~x for unsigned: XOR with the width mask so result stays within bit width.
            long uintMask = uintType.Bits == 64 ? -1L : (1L << uintType.Bits) - 1L;
            int maskTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(maskTemp, uintMask));
            int xorTemp = NewTemp();
            Emit(new IrInst.XorInt(xorTemp, operandTemp, maskTemp));
            // Result already fits in width, no extra masking needed.
            return (xorTemp, uintType);
        }

        if (prunedOperandType is not TypeRef.TInt)
        {
            ReportDiagnostic(GetSpan(bitwiseNot), $"'~' requires Int or unsigned integer, got {Pretty(prunedOperandType)}.", DiagnosticCodes.TypeMismatch);
            return CreateIntErrorFallback();
        }

        int allOnes = NewTemp();
        Emit(new IrInst.LoadConstInt(allOnes, -1));
        int target = NewTemp();
        Emit(new IrInst.XorInt(target, operandTemp, allOnes));
        return (target, new TypeRef.TInt());
    }

    private (int, TypeRef) LowerLogicalNot(Expr.LogicalNot logicalNot)
    {
        using var diagnosticSpan = PushDiagnosticSpan(logicalNot);
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        (int operandTemp, TypeRef operandType) = LowerExpr(logicalNot.Operand);
        if (RecordMappedUnaryTrait("Not", "not", operandTemp, operandType, GetSpan(logicalNot)) is { } traitNot)
        {
            return traitNot;
        }
        TypeRef prunedOperandType = Prune(operandType);
        if (prunedOperandType is TypeRef.TVar)
        {
            Unify(prunedOperandType, new TypeRef.TBool());
        }
        else if (prunedOperandType is not TypeRef.TBool)
        {
            ReportDiagnostic(
                GetSpan(logicalNot),
                $"'!' requires Bool, got {Pretty(prunedOperandType)}.",
                DiagnosticCodes.TypeMismatch);
            int fallback = NewTemp();
            Emit(new IrInst.LoadConstBool(fallback, false));
            return (fallback, new TypeRef.TBool());
        }

        int falseTemp = NewTemp();
        Emit(new IrInst.LoadConstBool(falseTemp, false));
        int target = NewTemp();
        Emit(new IrInst.CmpIntEq(target, operandTemp, falseTemp));
        return (target, new TypeRef.TBool());
    }

    /// <summary>
    /// Lowers short-circuit <c>Left &amp;&amp; Right</c> by desugaring to <c>if Left then Right else
    /// false</c> and delegating to <see cref="LowerIf"/>. Unlike <c>+</c>/<c>==</c>, this can't be a
    /// plain trait-dispatched binary op: the right operand must not be evaluated unless the left
    /// operand is true, which no trait method call (always eager) can express. Reusing <see
    /// cref="LowerIf"/> gets its ownership/TCO/reuse-token handling for free instead of duplicating
    /// it for what is, semantically, exactly a two-armed conditional.
    /// </summary>
    private (int, TypeRef) LowerLogicalAnd(Expr.LogicalAnd and, LoweredValueRequest request)
    {
        using TcoTailPositionScope operandTail = ShortCircuitOperandTailScope();
        return LowerIf(ShortCircuitAsIf(and), request);
    }

    /// <summary>
    /// Lowers short-circuit <c>Left || Right</c> by desugaring to <c>if Left then true else Right</c>
    /// and delegating to <see cref="LowerIf"/>. See <see cref="LowerLogicalAnd"/> for why this can't
    /// be a plain trait-dispatched binary op.
    /// </summary>
    private (int, TypeRef) LowerLogicalOr(Expr.LogicalOr or, LoweredValueRequest request)
    {
        using TcoTailPositionScope operandTail = ShortCircuitOperandTailScope();
        return LowerIf(ShortCircuitAsIf(or), request);
    }

    // A program is desugared before analysis (DesugarShortCircuitOperators), so an operator reaches
    // lowering only with that rewrite switched off. The analyses then do not see its right operand as
    // a tail, and lowering it as one handed a loop parameter a value they called unchanged: an arena
    // list grown on that edge was reset away under a pass-through edge. Lowered as an ordinary call
    // the operand matches what the analyses assumed.
    private TcoTailPositionScope ShortCircuitOperandTailScope()
        => new(!ShortCircuitTailAnalysisEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_SHORTCIRCUITNONTAIL") is null
                ? _tcoCtx
                : null);

    private (int, TypeRef) LowerGreaterThan(Expr.GreaterThan gt)
    {
        using var diagnosticSpan = PushDiagnosticSpan(gt);
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        var (leftTemp, leftType) = LowerExpr(gt.Left);
        var (rightTemp, rightType) = LowerExpr(gt.Right);

        if (RecordMappedBinaryTrait("Ord", "greater", leftTemp, rightTemp, leftType, rightType, true, GetSpan(gt)) is { } traitGreater)
        {
            return traitGreater;
        }

        return LowerNumericComparisonOp(gt, leftTemp, leftType, rightTemp, rightType, (target, left, right) => new IrInst.CmpIntGt(target, left, right), (target, left, right) => new IrInst.CmpFloatGt(target, left, right), (target, left, right) => new IrInst.CmpUIntGt(target, left, right), "'>'");
    }

    private (int, TypeRef) LowerGreaterOrEqual(Expr.GreaterOrEqual ge)
    {
        using var diagnosticSpan = PushDiagnosticSpan(ge);
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        var (leftTemp, leftType) = LowerExpr(ge.Left);
        var (rightTemp, rightType) = LowerExpr(ge.Right);

        if (RecordMappedBinaryTrait("Ord", "greaterOrEqual", leftTemp, rightTemp, leftType, rightType, true, GetSpan(ge)) is { } traitGreaterEqual)
        {
            return traitGreaterEqual;
        }

        return LowerNumericComparisonOp(ge, leftTemp, leftType, rightTemp, rightType, (target, left, right) => new IrInst.CmpIntGe(target, left, right), (target, left, right) => new IrInst.CmpFloatGe(target, left, right), (target, left, right) => new IrInst.CmpUIntGe(target, left, right), "'>='");
    }

    private (int, TypeRef) LowerLessThan(Expr.LessThan lt)
    {
        using var diagnosticSpan = PushDiagnosticSpan(lt);
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        var (leftTemp, leftType) = LowerExpr(lt.Left);
        var (rightTemp, rightType) = LowerExpr(lt.Right);

        if (RecordMappedBinaryTrait("Ord", "less", leftTemp, rightTemp, leftType, rightType, true, GetSpan(lt)) is { } traitLess)
        {
            return traitLess;
        }

        return LowerNumericComparisonOp(lt, leftTemp, leftType, rightTemp, rightType, (target, left, right) => new IrInst.CmpIntLt(target, left, right), (target, left, right) => new IrInst.CmpFloatLt(target, left, right), (target, left, right) => new IrInst.CmpUIntLt(target, left, right), "'<'");
    }

    private (int, TypeRef) LowerLessOrEqual(Expr.LessOrEqual le)
    {
        using var diagnosticSpan = PushDiagnosticSpan(le);
        using var operandScope = new TcoTailPositionScope(_tcoCtx);
        var (leftTemp, leftType) = LowerExpr(le.Left);
        var (rightTemp, rightType) = LowerExpr(le.Right);

        if (RecordMappedBinaryTrait("Ord", "lessOrEqual", leftTemp, rightTemp, leftType, rightType, true, GetSpan(le)) is { } traitLessEqual)
        {
            return traitLessEqual;
        }

        return LowerNumericComparisonOp(le, leftTemp, leftType, rightTemp, rightType, (target, left, right) => new IrInst.CmpIntLe(target, left, right), (target, left, right) => new IrInst.CmpFloatLe(target, left, right), (target, left, right) => new IrInst.CmpUIntLe(target, left, right), "'<='");
    }

    private (int, TypeRef) LowerEqual(Expr.Equal eq)
    {
        return LowerEqualityOp(eq.Left, eq.Right, negate: false);
    }

    private (int, TypeRef) LowerNotEqual(Expr.NotEqual ne)
    {
        return LowerEqualityOp(ne.Left, ne.Right, negate: true);
    }

    private (int, TypeRef) LowerResultPipe(Expr.ResultPipe pipe)
    {
        using var diagnosticSpan = PushDiagnosticSpan(pipe);
        if (!TryGetStandardResultParts(out var resultSymbol, out var okConstructor, out ConstructorSymbol errorConstructor))
        {
            return ReturnNeverWithDummyTemp();
        }

        if (ResultPipeAsMatch(pipe.Left, pipe.Right, okConstructor, errorConstructor, mapsError: false) is { } match)
        {
            return LowerExpr(match).AsPair();
        }

        using var operandScope = new TcoTailPositionScope(_tcoCtx);

        var (leftTemp, leftType) = LowerExpr(pipe.Left);
        var errorType = NewTypeVar();
        var successType = NewTypeVar();
        var expectedLeftType = new TypeRef.TNamedType(resultSymbol, [errorType, successType]);
        Unify(leftType, expectedLeftType);

        if (!TryGetResultTypeArgs(Prune(leftType), resultSymbol, out errorType, out successType))
        {
            return ReturnNeverWithDummyTemp();
        }

        var (funcTemp, funcType) = LowerExpr(pipe.Right);
        var returnType = NewTypeVar();
        // The expected arrow needs an OPEN row variable: a null row is the closed pure row, and
        // unifying the continuation's own open row against it forces it to `{}`, rejecting every
        // capability-performing continuation. The pipe applies the continuation, so its row is
        // subsumed into the ambient row exactly as an ordinary call's is.
        var continuationRow = NewTypeVar();
        Unify(funcType, new TypeRef.TFun(successType, returnType) { Row = continuationRow });
        SubsumeCalleeRow(continuationRow, GetSpan(pipe.Right));

        if (Prune(funcType) is not TypeRef.TFun and not TypeRef.TVar)
        {
            return ReturnNeverWithDummyTemp();
        }

        var prunedErrorType = Prune(errorType);
        var prunedReturnType = Prune(returnType);
        var isFlatMap = TryGetResultTypeArgs(prunedReturnType, resultSymbol, out var nestedErrorType, out var nestedSuccessType);
        if (isFlatMap)
        {
            Unify(prunedErrorType, nestedErrorType);
        }

        TypeRef resultType = isFlatMap
            ? new TypeRef.TNamedType(resultSymbol, [Prune(prunedErrorType), Prune(nestedSuccessType)])
            : new TypeRef.TNamedType(resultSymbol, [Prune(prunedErrorType), prunedReturnType]);

        return EmitResultPipeBranches(leftTemp, funcTemp, okConstructor, isFlatMap, resultType);
    }

    private (int, TypeRef) EmitResultPipeBranches(int leftTemp, int funcTemp, ConstructorSymbol okConstructor, bool isFlatMap, TypeRef resultType)
    {
        var resultSlot = NewLocal();
        var errorLabel = NewLabel("result_error");
        var endLabel = NewLabel("result_end");

        var tagTemp = NewTemp();
        var expectedOkTagTemp = NewTemp();
        var isOkTemp = NewTemp();
        Emit(new IrInst.GetAdtTag(tagTemp, leftTemp));
        Emit(new IrInst.LoadConstInt(expectedOkTagTemp, GetConstructorTag(okConstructor)));
        Emit(new IrInst.CmpIntEq(isOkTemp, tagTemp, expectedOkTagTemp));
        Emit(new IrInst.JumpIfFalse(isOkTemp, errorLabel));

        var payloadTemp = NewTemp();
        Emit(new IrInst.GetAdtField(payloadTemp, leftTemp, 0));
        var rhsResultTemp = NewTemp();
        Emit(new IrInst.CallClosure(rhsResultTemp, funcTemp, payloadTemp, ResultPipeContinuationRequestWord()));

        if (isFlatMap)
        {
            Emit(new IrInst.StoreLocal(resultSlot, rhsResultTemp));
        }
        else
        {
            var wrappedTemp = LowerSingleFieldConstructorValue(okConstructor, rhsResultTemp);
            Emit(new IrInst.StoreLocal(resultSlot, wrappedTemp));
        }

        Emit(new IrInst.Jump(endLabel));
        Emit(new IrInst.Label(errorLabel));
        Emit(new IrInst.StoreLocal(resultSlot, leftTemp));
        Emit(new IrInst.Label(endLabel));

        var resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return (resultTemp, Prune(resultType));
    }

    private int _resultPipeBinderCount;

    // `value |?> f` as `match value with | Ok(x) -> f(x) | Error(e) -> Error(e)` (`Ok(f(x))` when f
    // does not return a Result), and `value |!> g` as `match value with | Ok(x) -> Ok(x) | Error(e) ->
    // Error(g(e))`: the match releases an owned scrutinee and owns the continuation's result, where
    // the branch-and-call lowering left a reference-counted value or its payload with no owner. Only a
    // named continuation is rewritten: its value is pure to evaluate in the arm, and for `|?>` its
    // declared type says whether the pipe flattens (GRC_NO_RESULTPIPEMATCH).
    private Expr.Match? ResultPipeAsMatch(Expr left, Expr right, ConstructorSymbol okConstructor, ConstructorSymbol errorConstructor, bool mapsError)
    {
        if (!GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_RESULTPIPEMATCH") is not null
            || right is not (Expr.Var or Expr.QualifiedVar)
            || !_constructorSymbols.TryGetValue(okConstructor.Name, out ConstructorSymbol? ok) || !ReferenceEquals(ok, okConstructor)
            || !_constructorSymbols.TryGetValue(errorConstructor.Name, out ConstructorSymbol? error) || !ReferenceEquals(error, errorConstructor))
        {
            return null;
        }

        bool? flattens = mapsError ? false : ContinuationReturnsResult(right, okConstructor);
        if (flattens is null)
        {
            return null;
        }

        int id = _resultPipeBinderCount++;
        string okName = $"__result_pipe_ok_{id}";
        string errorName = $"__result_pipe_error_{id}";
        Expr okValue = new Expr.Var(okName);
        Expr errorValue = new Expr.Var(errorName);
        Expr okBody = mapsError
            ? new Expr.Call(new Expr.Var(okConstructor.Name), okValue)
            : flattens.Value
                ? new Expr.Call(right, okValue)
                : new Expr.Call(new Expr.Var(okConstructor.Name), new Expr.Call(right, okValue));
        Expr errorBody = new Expr.Call(new Expr.Var(errorConstructor.Name), mapsError ? new Expr.Call(right, errorValue) : errorValue);
        Expr.Match match = new(
            left,
            [
                new MatchCase(new Pattern.Constructor(okConstructor.Name, [new Pattern.Var(okName)]), okBody),
                new MatchCase(new Pattern.Constructor(errorConstructor.Name, [new Pattern.Var(errorName)]), errorBody),
            ]);
        TextSpan span = GetSpan(right);
        foreach (Expr synthesized in new[] { okValue, errorValue, okBody, errorBody })
        {
            AstSpans.Set(synthesized, span);
        }

        AstSpans.Set(match, CombineSpans(left, right));
        return match;
    }

    // Whether a named continuation's declared type returns a Result: null when its result type is
    // still a variable, so the pipe's flattening is decided only by the lowered call.
    private bool? ContinuationReturnsResult(Expr right, ConstructorSymbol okConstructor)
    {
        TypeRef? type = right switch
        {
            Expr.Var variable => Lookup(variable.Name)?.Type,
            _ => null,
        };
        if (type is null || Prune(type) is not TypeRef.TFun function)
        {
            return null;
        }

        return Prune(function.Ret) switch
        {
            TypeRef.TVar => null,
            TypeRef.TNamedType named => named.Symbol.Constructors.Any(constructor => ReferenceEquals(constructor, okConstructor)),
            _ => false,
        };
    }

    // A result pipe keeps its continuation's result as an arena value: it stores it in the pipe's
    // result, or in the arena constructor wrapping it, and never releases it. The continuation is
    // asked for an arena result, so one that built its result on the reference-counted heap copies
    // it into the arena and releases its own instead of handing over a reference nothing releases.
    private int ResultPipeContinuationRequestWord()
        => Environment.GetEnvironmentVariable("GRC_NO_RESULTPIPEARENAREQUEST") is null
            && GeneralRcEnabled
            ? EmitArenaResultRequestWord(-1)
            : -1;

    private (int, TypeRef) LowerResultMapErrorPipe(Expr.ResultMapErrorPipe pipe)
    {
        using var diagnosticSpan = PushDiagnosticSpan(pipe);
        if (!TryGetStandardResultParts(out var resultSymbol, out ConstructorSymbol okConstructor, out var errorConstructor))
        {
            return ReturnNeverWithDummyTemp();
        }

        if (ResultPipeAsMatch(pipe.Left, pipe.Right, okConstructor, errorConstructor, mapsError: true) is { } match)
        {
            return LowerExpr(match).AsPair();
        }

        using var operandScope = new TcoTailPositionScope(_tcoCtx);

        var (leftTemp, leftType) = LowerExpr(pipe.Left);
        var errorType = NewTypeVar();
        var successType = NewTypeVar();
        var expectedLeftType = new TypeRef.TNamedType(resultSymbol, [errorType, successType]);
        Unify(leftType, expectedLeftType);

        if (!TryGetResultTypeArgs(Prune(leftType), resultSymbol, out errorType, out successType))
        {
            return ReturnNeverWithDummyTemp();
        }

        var (funcTemp, funcType) = LowerExpr(pipe.Right);
        var mappedErrorType = NewTypeVar();
        var continuationRow = NewTypeVar();
        Unify(funcType, new TypeRef.TFun(errorType, mappedErrorType) { Row = continuationRow });
        SubsumeCalleeRow(continuationRow, GetSpan(pipe.Right));

        if (Prune(funcType) is not TypeRef.TFun and not TypeRef.TVar)
        {
            return ReturnNeverWithDummyTemp();
        }

        TypeRef resultType = new TypeRef.TNamedType(resultSymbol, [Prune(mappedErrorType), Prune(successType)]);
        return EmitResultMapErrorBranches(leftTemp, funcTemp, errorConstructor, resultType);
    }

    private (int, TypeRef) EmitResultMapErrorBranches(int leftTemp, int funcTemp, ConstructorSymbol errorConstructor, TypeRef resultType)
    {
        var resultSlot = NewLocal();
        var errorLabel = NewLabel("result_map_error");
        var endLabel = NewLabel("result_map_error_end");

        var tagTemp = NewTemp();
        var expectedErrorTagTemp = NewTemp();
        var isErrorTemp = NewTemp();
        Emit(new IrInst.GetAdtTag(tagTemp, leftTemp));
        Emit(new IrInst.LoadConstInt(expectedErrorTagTemp, GetConstructorTag(errorConstructor)));
        Emit(new IrInst.CmpIntEq(isErrorTemp, tagTemp, expectedErrorTagTemp));
        Emit(new IrInst.JumpIfFalse(isErrorTemp, errorLabel));

        var payloadTemp = NewTemp();
        Emit(new IrInst.GetAdtField(payloadTemp, leftTemp, 0));
        var mappedPayloadTemp = NewTemp();
        Emit(new IrInst.CallClosure(mappedPayloadTemp, funcTemp, payloadTemp, ResultPipeContinuationRequestWord()));
        var wrappedTemp = LowerSingleFieldConstructorValue(errorConstructor, mappedPayloadTemp);
        Emit(new IrInst.StoreLocal(resultSlot, wrappedTemp));
        Emit(new IrInst.Jump(endLabel));

        Emit(new IrInst.Label(errorLabel));
        Emit(new IrInst.StoreLocal(resultSlot, leftTemp));
        Emit(new IrInst.Label(endLabel));

        var resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return (resultTemp, Prune(resultType));
    }

    private (int, TypeRef) LowerEqualityOpCore(Expr left, Expr right, bool negate)
    {
        using var diagnosticSpan = PushDiagnosticSpan(CombineSpans(left, right));
        var (leftTemp, leftType) = LowerExpr(left);
        var (rightTemp, rightType) = LowerExpr(right);

        var leftPruned = Prune(leftType);
        var rightPruned = Prune(rightType);

        if (RecordMappedBinaryTrait("Eq", negate ? "notEqual" : "equal", leftTemp, rightTemp, leftType, rightType, true, CombineSpans(left, right)) is { } traitEquality)
        {
            return traitEquality;
        }

        (leftPruned, rightPruned) = ResolveEqualityOperandTypes(leftPruned, rightPruned);

        if ((leftPruned is TypeRef.TInt && rightPruned is TypeRef.TInt)
            || (leftPruned is TypeRef.TRune && rightPruned is TypeRef.TRune))
        {
            int target = NewTemp();
            Emit(negate ? new IrInst.CmpIntNe(target, leftTemp, rightTemp) : new IrInst.CmpIntEq(target, leftTemp, rightTemp));
            return (target, new TypeRef.TBool());
        }

        // Booleans are represented as i64 0/1, so they compare with the integer equality ops.
        if (leftPruned is TypeRef.TBool && rightPruned is TypeRef.TBool)
        {
            int target = NewTemp();
            Emit(negate ? new IrInst.CmpIntNe(target, leftTemp, rightTemp) : new IrInst.CmpIntEq(target, leftTemp, rightTemp));
            return (target, new TypeRef.TBool());
        }

        if (leftPruned is TypeRef.TBigInt && rightPruned is TypeRef.TBigInt)
        {
            return LowerBigIntEquality(leftTemp, rightTemp, negate);
        }

        if (leftPruned is TypeRef.TUInt luint && rightPruned is TypeRef.TUInt ruint)
        {
            return LowerUIntEquality(left, right, leftTemp, rightTemp, luint, ruint, negate);
        }

        if (leftPruned is TypeRef.TFloat && rightPruned is TypeRef.TFloat)
        {
            int target = NewTemp();
            Emit(negate ? new IrInst.CmpFloatNe(target, leftTemp, rightTemp) : new IrInst.CmpFloatEq(target, leftTemp, rightTemp));
            return (target, new TypeRef.TBool());
        }

        if (leftPruned is TypeRef.TStr && rightPruned is TypeRef.TStr)
        {
            return LowerStrEquality(leftTemp, rightTemp, negate);
        }

        return ReportEqualityTypeMismatch(leftPruned, rightPruned, negate);
    }

    // The primitive comparison borrows both strings, as the trait method does: a string no binding
    // owns (a call's result) is released after it.
    private (int, TypeRef) LowerStrEquality(int leftTemp, int rightTemp, bool negate)
    {
        int target = NewTemp();
        Emit(negate ? new IrInst.CmpStrNe(target, leftTemp, rightTemp) : new IrInst.CmpStrEq(target, leftTemp, rightTemp));
        if (Environment.GetEnvironmentVariable("GRC_NO_STRCOMPAREOPERAND") is null)
        {
            ReleaseUnboundStringOperand(leftTemp);
            ReleaseUnboundStringOperand(rightTemp);
        }

        return (target, new TypeRef.TBool());
    }

    // Resolve type variables: prefer the other side's concrete type, defaulting to Int
    private (TypeRef Left, TypeRef Right) ResolveEqualityOperandTypes(TypeRef leftPruned, TypeRef rightPruned)
    {
        if (leftPruned is TypeRef.TVar)
        {
            TypeRef resolved = rightPruned switch
            {
                TypeRef.TStr => new TypeRef.TStr(),
                TypeRef.TFloat => new TypeRef.TFloat(),
                TypeRef.TRune => new TypeRef.TRune(),
                TypeRef.TBool => new TypeRef.TBool(),
                TypeRef.TBigInt => new TypeRef.TBigInt(),
                TypeRef.TUInt u => (TypeRef)new TypeRef.TUInt(u.Bits),
                _ => new TypeRef.TInt()
            };
            Unify(leftPruned, resolved);
            leftPruned = resolved;
        }
        if (rightPruned is TypeRef.TVar)
        {
            TypeRef resolved = leftPruned switch
            {
                TypeRef.TStr => new TypeRef.TStr(),
                TypeRef.TFloat => new TypeRef.TFloat(),
                TypeRef.TRune => new TypeRef.TRune(),
                TypeRef.TBool => new TypeRef.TBool(),
                TypeRef.TBigInt => new TypeRef.TBigInt(),
                TypeRef.TUInt u => (TypeRef)new TypeRef.TUInt(u.Bits),
                _ => new TypeRef.TInt()
            };
            Unify(rightPruned, resolved);
            rightPruned = resolved;
        }

        return (leftPruned, rightPruned);
    }

    private (int, TypeRef) LowerBigIntEquality(int leftTemp, int rightTemp, bool negate)
    {
        int cmpTemp = NewTemp();
        Emit(new IrInst.BigIntCompare(cmpTemp, leftTemp, rightTemp));
        ReleaseConsumedBigIntOperands(leftTemp, rightTemp);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int target = NewTemp();
        Emit(negate ? new IrInst.CmpIntNe(target, cmpTemp, zeroTemp) : new IrInst.CmpIntEq(target, cmpTemp, zeroTemp));
        return (target, new TypeRef.TBool());
    }

    private (int, TypeRef) LowerUIntEquality(Expr left, Expr right, int leftTemp, int rightTemp, TypeRef.TUInt luint, TypeRef.TUInt ruint, bool negate)
    {
        if (luint.Bits != ruint.Bits)
        {
            var uintWidthTypes = PrettyPair(luint, ruint);
            var eqOp = negate ? "!=" : "==";
            ReportDiagnostic(CombineSpans(left, right), $"'{eqOp}' requires matching unsigned widths, got {uintWidthTypes.Left} and {uintWidthTypes.Right}.", DiagnosticCodes.TypeMismatch);
            int boolFallback = NewTemp();
            Emit(new IrInst.LoadConstBool(boolFallback, false));
            return (boolFallback, new TypeRef.TBool());
        }
        int target = NewTemp();
        Emit(negate ? new IrInst.CmpIntNe(target, leftTemp, rightTemp) : new IrInst.CmpIntEq(target, leftTemp, rightTemp));
        return (target, new TypeRef.TBool());
    }

    private (int, TypeRef) ReportEqualityTypeMismatch(TypeRef leftPruned, TypeRef rightPruned, bool negate)
    {
        var op = negate ? "!=" : "==";
        var equalityTypes = PrettyPair(leftPruned, rightPruned);
        ReportDiagnostic(0, $"'{op}' requires Int{op}Int, Float{op}Float, or Str{op}Str, got {equalityTypes.Left} and {equalityTypes.Right}.", DiagnosticCodes.TypeMismatch);
        int errorTemp = NewTemp();
        Emit(new IrInst.LoadConstBool(errorTemp, false));
        return (errorTemp, new TypeRef.TBool());
    }

    private (int, TypeRef) LowerNumericBinaryOp(
        Expr expr,
        int leftTemp,
        TypeRef leftType,
        int rightTemp,
        TypeRef rightType,
        Func<int, int, int, IrInst> intFactory,
        Func<int, int, int, IrInst> floatFactory,
        string op,
        Func<int, int, int, IrInst>? uintFactory = null,
        string? bigIntOp = null)
    {
        var (resolvedLeft, resolvedRight) = ResolveNumericOperandTypes(leftType, rightType);

        if (resolvedLeft is TypeRef.TInt && resolvedRight is TypeRef.TInt)
        {
            int target = NewTemp();
            Emit(intFactory(target, leftTemp, rightTemp));
            return (target, new TypeRef.TInt());
        }

        if (bigIntOp is not null && resolvedLeft is TypeRef.TBigInt && resolvedRight is TypeRef.TBigInt)
        {
            int target = NewTemp();
            Emit(new IrInst.BigIntBinary(target, leftTemp, rightTemp, bigIntOp));
            ReleaseConsumedBigIntOperands(leftTemp, rightTemp);
            return (target, new TypeRef.TBigInt());
        }

        if (resolvedLeft is TypeRef.TUInt luint && resolvedRight is TypeRef.TUInt ruint)
        {
            if (luint.Bits != ruint.Bits)
            {
                var uintWidthTypes = PrettyPair(resolvedLeft, resolvedRight);
                ReportDiagnostic(GetSpan(expr), $"{op} requires matching unsigned widths, got {uintWidthTypes.Left} and {uintWidthTypes.Right}.", DiagnosticCodes.TypeMismatch);
                return CreateIntErrorFallback();
            }
            int raw = NewTemp();
            Emit((uintFactory ?? intFactory)(raw, leftTemp, rightTemp));
            int wrapped = EmitUIntMask(raw, luint.Bits);
            return (wrapped, luint);
        }

        if (resolvedLeft is TypeRef.TFloat && resolvedRight is TypeRef.TFloat)
        {
            int target = NewTemp();
            Emit(floatFactory(target, leftTemp, rightTemp));
            return (target, new TypeRef.TFloat());
        }

        var types = PrettyPair(resolvedLeft, resolvedRight);
        ReportDiagnostic(GetSpan(expr), $"{op} requires Int{op}Int or Float{op}Float, got {types.Left} and {types.Right}.", DiagnosticCodes.TypeMismatch);
        return CreateIntErrorFallback();
    }

    private (int, TypeRef) LowerIntBinaryOp(
        Expr expr,
        int leftTemp,
        TypeRef leftType,
        int rightTemp,
        TypeRef rightType,
        Func<int, int, int, IrInst> intFactory,
        string op)
    {
        var left = Prune(leftType);
        var right = Prune(rightType);

        if (left is TypeRef.TVar)
        {
            TypeRef resolved = right is TypeRef.TUInt u ? (TypeRef)new TypeRef.TUInt(u.Bits) : new TypeRef.TInt();
            Unify(left, resolved);
            left = resolved;
        }

        if (right is TypeRef.TVar)
        {
            TypeRef resolved = left is TypeRef.TUInt u ? (TypeRef)new TypeRef.TUInt(u.Bits) : new TypeRef.TInt();
            Unify(right, resolved);
            right = resolved;
        }

        if (left is TypeRef.TInt && right is TypeRef.TInt)
        {
            int target = NewTemp();
            Emit(intFactory(target, leftTemp, rightTemp));
            return (target, new TypeRef.TInt());
        }

        if (left is TypeRef.TUInt luint && right is TypeRef.TUInt ruint)
        {
            if (luint.Bits != ruint.Bits)
            {
                var uintWidthTypes = PrettyPair(left, right);
                ReportDiagnostic(GetSpan(expr), $"{op} requires matching unsigned widths, got {uintWidthTypes.Left} and {uintWidthTypes.Right}.", DiagnosticCodes.TypeMismatch);
                return CreateIntErrorFallback();
            }
            int raw = NewTemp();
            Emit(intFactory(raw, leftTemp, rightTemp));
            int wrapped = EmitUIntMask(raw, luint.Bits);
            return (wrapped, luint);
        }

        var types = PrettyPair(left, right);
        ReportDiagnostic(GetSpan(expr), $"{op} requires Int{op}Int, got {types.Left} and {types.Right}.", DiagnosticCodes.TypeMismatch);
        return CreateIntErrorFallback();
    }

    private (int, TypeRef) CreateIntErrorFallback()
    {
        int fallback = NewTemp();
        Emit(new IrInst.LoadConstInt(fallback, 0));
        return (fallback, new TypeRef.TInt());
    }

    private (int, TypeRef) LowerNumericComparisonOp(
        Expr expr,
        int leftTemp,
        TypeRef leftType,
        int rightTemp,
        TypeRef rightType,
        Func<int, int, int, IrInst> intFactory,
        Func<int, int, int, IrInst> floatFactory,
        Func<int, int, int, IrInst>? uintFactory,
        string op)
    {
        var (resolvedLeft, resolvedRight) = ResolveNumericOperandTypes(leftType, rightType);

        if ((resolvedLeft is TypeRef.TInt && resolvedRight is TypeRef.TInt)
            || (resolvedLeft is TypeRef.TRune && resolvedRight is TypeRef.TRune))
        {
            int target = NewTemp();
            Emit(intFactory(target, leftTemp, rightTemp));
            return (target, new TypeRef.TBool());
        }

        // BigInt ordering: compare(a, b) yields -1/0/1, then apply the Int predicate against 0.
        if (resolvedLeft is TypeRef.TBigInt && resolvedRight is TypeRef.TBigInt)
        {
            int cmpTemp = NewTemp();
            Emit(new IrInst.BigIntCompare(cmpTemp, leftTemp, rightTemp));
            ReleaseConsumedBigIntOperands(leftTemp, rightTemp);
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int target = NewTemp();
            Emit(intFactory(target, cmpTemp, zeroTemp));
            return (target, new TypeRef.TBool());
        }

        if (resolvedLeft is TypeRef.TUInt luint && resolvedRight is TypeRef.TUInt ruint)
        {
            if (luint.Bits != ruint.Bits)
            {
                var uintWidthTypes = PrettyPair(resolvedLeft, resolvedRight);
                ReportDiagnostic(GetSpan(expr), $"{op} requires matching unsigned widths, got {uintWidthTypes.Left} and {uintWidthTypes.Right}.", DiagnosticCodes.TypeMismatch);
                int boolFallback = NewTemp();
                Emit(new IrInst.LoadConstBool(boolFallback, false));
                return (boolFallback, new TypeRef.TBool());
            }
            int target = NewTemp();
            Emit((uintFactory ?? intFactory)(target, leftTemp, rightTemp));
            return (target, new TypeRef.TBool());
        }

        if (resolvedLeft is TypeRef.TFloat && resolvedRight is TypeRef.TFloat)
        {
            int target = NewTemp();
            Emit(floatFactory(target, leftTemp, rightTemp));
            return (target, new TypeRef.TBool());
        }

        var types = PrettyPair(resolvedLeft, resolvedRight);
        ReportDiagnostic(GetSpan(expr), $"{op} requires Int{op}Int or Float{op}Float, got {types.Left} and {types.Right}.", DiagnosticCodes.TypeMismatch);
        int fallback = NewTemp();
        Emit(new IrInst.LoadConstBool(fallback, false));
        return (fallback, new TypeRef.TBool());
    }

    private (TypeRef Left, TypeRef Right) ResolveNumericOperandTypes(TypeRef leftType, TypeRef rightType)
    {
        var left = Prune(leftType);
        var right = Prune(rightType);

        if (left is TypeRef.TVar)
        {
            TypeRef resolved = right switch
            {
                TypeRef.TFloat => new TypeRef.TFloat(),
                TypeRef.TRune => new TypeRef.TRune(),
                TypeRef.TBigInt => new TypeRef.TBigInt(),
                TypeRef.TUInt u => (TypeRef)new TypeRef.TUInt(u.Bits),
                _ => new TypeRef.TInt()
            };
            Unify(left, resolved);
            left = resolved;
        }

        if (right is TypeRef.TVar)
        {
            TypeRef resolved = left switch
            {
                TypeRef.TFloat => new TypeRef.TFloat(),
                TypeRef.TRune => new TypeRef.TRune(),
                TypeRef.TBigInt => new TypeRef.TBigInt(),
                TypeRef.TUInt u => (TypeRef)new TypeRef.TUInt(u.Bits),
                _ => new TypeRef.TInt()
            };
            Unify(right, resolved);
            right = resolved;
        }

        return (left, right);
    }
}
