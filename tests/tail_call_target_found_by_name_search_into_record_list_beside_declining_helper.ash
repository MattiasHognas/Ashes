// expect: 5 __recgroup_7 1000 yes
// A string found in a syntax tree's call head by an equality search becomes a record field in a list; the list and the record are dropped, the string read after 1,000 further allocations. Beside a used declining helper.
type Ex =
    | ExVar(Str)
    | ExCall(Ex, Ex)
    | ExLit(Int)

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
        | ExCall(f, _arg) -> findCalledTarget(targetNames)(arity)(count + 1)(f)
        | ExVar(v) ->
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
            let call =
                TailCall(
                    targetName = target,
                    argumentCount = arity,
                    isCrossMember = true
                )
            in call :: acc
        | None -> acc

let hasTail expr name arity =
    (let calls = checkTailApp(name :: [])(arity)(expr)([])
    in
        match calls with
            | [] -> false
            | _ -> true)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) + "x" :: acc)

let targetsOf expr name arity =
    match checkTailApp(name :: [])(arity)(expr)([]) with
        | [] -> "none"
        | call :: _ -> call.targetName

let nm = "__recgroup_" + Ashes.Text.fromInt(7)

let e =
    ExCall(ExCall(ExVar(nm))(ExLit(1)))(ExLit(2))

let t = targetsOf(e)(nm)(2)

let junk = burn(1000)([])

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Text.byteLength(usedThunk(0) + "")) + " " + t + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)) + " " + (if hasTail(e)(nm)(2)
then "yes"
else "no"))
