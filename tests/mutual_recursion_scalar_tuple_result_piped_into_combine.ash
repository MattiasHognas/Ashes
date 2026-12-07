// expect: 100
// A recursive group's members return a tuple of two flags; one pipes its sibling's result into a
// combining function and the caller matches the outer result. A tuple of scalars only holds no
// heap part, so the call's result is neither taken over nor copied onto the heap.
type Expr =
    | EVar(Str)
    | ELit(Int)
    | EIf(Expr, Expr, Expr)
    | EMatch(Expr, List((Str, Expr)))

let combineArms (left: (Bool, Bool)) (right: (Bool, Bool)) =
    match (left, right) with
        | ((leftQualifies, leftReturns), (rightQualifies, rightReturns)) -> (leftQualifies && rightQualifies, leftReturns || rightReturns)

let recursive terminalArmsAt (parameter: Str) (depth: Int) (expression: Expr) =
    if depth > 32
    then (false, false)
    else
        match expression with
            | EVar(name) -> (name == parameter, name == parameter)
            | EIf(_condition, thenBranch, elseBranch) ->
                elseBranch
                |> terminalArmsAt(parameter)(depth + 1)
                |> combineArms(terminalArmsAt(parameter)(depth + 1)(thenBranch))
            | EMatch(_scrutinee, []) -> (false, false)
            | EMatch(_scrutinee, arms) -> everyArmAt(parameter)(depth + 1)(arms)
            | ELit(_) -> (true, false)
and everyArmAt (parameter: Str) (depth: Int) (arms: List((Str, Expr))) =
    match arms with
        | [] -> (true, false)
        | (binder, body) :: rest ->
            if binder == parameter
            then (false, false)
            else
                rest
                |> everyArmAt(parameter)(depth)
                |> combineArms(terminalArmsAt(parameter)(depth)(body))

let returnsParameterOrFreshValue (parameter: Str) (body: Expr) =
    match terminalArmsAt(parameter)(0)(body) with
        | (qualifies, returnsParameter) -> qualifies && returnsParameter

let sample =
    EIf(EVar("c"))(EMatch(EVar("x"))([("a", EVar("p")), ("b", ELit(1)), ("c", EIf(EVar("q"))(EVar("p"))(ELit(2)))]))(EVar("p"))

let recursive loop (n: Int) (count: Int) =
    if n == 0
    then count
    else
        if returnsParameterOrFreshValue("p")(sample)
        then loop(n - 1)(count + 1)
        else loop(n - 1)(count)

0
|> loop(100)
|> Ashes.IO.print
