// expect: false,false,true,false
// A match arm whose value is an owned pair of scalars (the result of a closure applied to another
// call's result) joined beside arms building their pair in the arena. The arm releases its pattern
// owners between storing the pair and restoring its arena window, so the arena copy of the pair is
// made behind that restore, or the restore reclaims the copy and a later allocation overwrites it.
type Expr =
    | ExprAt(Int, Expr)
    | ExprLet(Str, Expr, Expr)
    | ExprVar(Str)
    | ExprIf(Expr, Expr, Expr)
    | ExprMatch(Expr, List((Str, Expr, Maybe(Expr))))
    | ExprCall(Str, Expr)

let maximumDepth = 32

let combineArms (left: (Bool, Bool)) (right: (Bool, Bool)) =
    match (left, right) with
        | ((leftQualifies, leftReturns), (rightQualifies, rightReturns)) -> (leftQualifies && rightQualifies, leftReturns || rightReturns)

let recursive terminalArmsAt (isFresh: Expr -> Bool) (parameter: Str) (depth: Int) (expression: Expr) =
    if depth > maximumDepth
    then (false, false)
    else
        match expression with
            | ExprAt(_span, inner) -> terminalArmsAt(isFresh)(parameter)(depth)(inner)
            | ExprLet(name, _value, body) ->
                if name == parameter
                then (false, false)
                else terminalArmsAt(isFresh)(parameter)(depth + 1)(body)
            | ExprVar(name) -> (name == parameter, name == parameter)
            | ExprIf(_condition, thenBranch, elseBranch) ->
                elseBranch
                |> terminalArmsAt(isFresh)(parameter)(depth + 1)
                |> combineArms(terminalArmsAt(isFresh)(parameter)(depth + 1)(thenBranch))
            | ExprMatch(_scrutinee, []) -> (false, false)
            | ExprMatch(_scrutinee, arms) -> everyArmAt(isFresh)(parameter)(depth + 1)(arms)
            | other -> (isFresh(other), false)
and everyArmAt (isFresh: Expr -> Bool) (parameter: Str) (depth: Int) (arms: List((Str, Expr, Maybe(Expr)))) =
    match arms with
        | [] -> (true, false)
        | (pattern, body, _guard) :: rest ->
            if pattern == parameter
            then (false, false)
            else
                rest
                |> everyArmAt(isFresh)(parameter)(depth)
                |> combineArms(terminalArmsAt(isFresh)(parameter)(depth)(body))

let returnsParameterOrFreshValue (isFresh: Expr -> Bool) (parameter: Str) (body: Expr) =
    match terminalArmsAt(isFresh)(parameter)(0)(body) with
        | (qualifies, returnsParameter) -> qualifies && returnsParameter

let isCall (limit: Int) (expression: Expr) =
    match expression with
        | ExprCall(name, _argument) -> Ashes.Text.length(name) < limit
        | _ -> false

let okOf (name: Str) = ExprCall("Ok")(ExprVar(name))

let branchOf (thenBranch: Expr) (elseBranch: Expr) =
    elseBranch
    |> ExprIf(ExprVar("negative"))(thenBranch)
    |> ExprAt(1)

let bodyOf (thenBranch: Expr) (elseBranch: Expr) = ExprMatch(ExprVar("magnitude"))([("ok", branchOf(thenBranch)(elseBranch), None), ("error", ExprCall("Error")(ExprVar("message")), None)])

let show (flag: Bool) =
    if flag
    then "true"
    else "false"

let answer (thenBranch: Expr) (elseBranch: Expr) =
    elseBranch
    |> bodyOf(thenBranch)
    |> returnsParameterOrFreshValue(given (arm: Expr) -> isCall(9)(arm))("magnitude")
    |> show

["value"
|> okOf
|> answer(okOf("value")), "value"
|> okOf
|> answer(ExprVar("value")), "value"
|> okOf
|> answer(ExprVar("magnitude")), answer(ExprVar("magnitude"))(ExprVar("other"))]
|> Ashes.Text.join(",")
|> Ashes.IO.print
