// expect: used! count1,count1,count1,count1,count1|5|1000
// A match arm on `Some(target)` builds an arena record holding the pattern-bound string in a
// `let`, then conses it onto the accumulator as the arm's result. The cons cell reaches the
// arm's store through the `let`'s slot. Each string comes out of a fresh expression released
// right after the call, and the kept records are read after 1,000 further allocations.
// Beside a used generic thunk, called once and its result printed before the rest.
type Ex =
    | EVar(Str)
    | ECall(Ex, Ex, Bool, Int)
    | EAt(Int, Ex)
    | EInt(Int)

type TailCall =
    | targetName: Str
    | argumentCount: Int
    | isCrossMember: Bool

let recursive containsName name list =
    match list with
        | [] -> false
        | x :: rest ->
            if x == name
            then true
            else containsName(name)(rest)

let recursive findCalledTarget targetNames arity count expr =
    match expr with
        | EAt(_span, inner) -> findCalledTarget(targetNames)(arity)(count)(inner)
        | ECall(f, _arg, _sugar, _layout) -> findCalledTarget(targetNames)(arity)(count + 1)(f)
        | EVar(v) ->
            if count == arity
            then
                if containsName(v)(targetNames)
                then Some(v)
                else None
            else None
        | _ -> None

let checkTailApp targetNames arity expr acc =
    match findCalledTarget(targetNames)(arity)(0)(expr) with
        | Some(target) ->
            let call = TailCall(targetName = target, argumentCount = arity, isCrossMember = true)
            in call :: acc
        | None -> acc

let freshCall (n: Int) =
    0
    |> ECall(EVar("count" + Ashes.Text.fromInt(n % 2)))(EInt(n))(false)
    |> EAt(n)

let recursive collect n acc =
    if n == 0
    then acc
    else
        acc
        |> checkTailApp(["count1"])(1)(freshCall(n))
        |> collect(n - 1)

let recursive noise n acc =
    if n == 0
    then acc
    else
        noise(n - 1)(acc + Ashes.Text.byteLength("noise" + Ashes.Text.fromInt(n)) - 5 - Ashes.Text.byteLength(Ashes.Text.fromInt(n)) + 1)

let recursive render calls =
    match calls with
        | [] -> ""
        | TailCall { targetName = name } :: [] -> name
        | TailCall { targetName = name } :: rest -> name + "," + render(rest)

let recursive countCalls calls =
    match calls with
        | [] -> 0
        | _call :: rest -> 1 + countCalls(rest)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let calls = collect(10)([])

let churn = noise(1000)(0)

Ashes.IO.print(render(calls) + "|" + Ashes.Text.fromInt(countCalls(calls)) + "|" + Ashes.Text.fromInt(churn))
