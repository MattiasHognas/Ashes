// expect: 5false
// The comparison of an arena cell over a loop parameter beside a used declining helper.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let usedLength = Ashes.Text.byteLength(usedThunk(0) + "")

type TypeExpr =
    | TypeName(Str)
    | TypeApplied(Str, List(TypeExpr))

type DispatchMember =
    | name: Str
    | parameters: List((Str, Maybe(TypeExpr)))

let recursive nthMember (index: Int) (members: List(DispatchMember)) =
    match members with
        | [] -> None
        | member :: rest ->
            if index == 0
            then Some(member)
            else nthMember(index - 1)(rest)

let recursive nthParameter (position: Int) (parameters: List((Str, Maybe(TypeExpr)))) =
    match parameters with
        | [] -> None
        | parameter :: rest ->
            if position == 0
            then Some(parameter)
            else nthParameter(position - 1)(rest)

let parameterNameAt (member: Int) (position: Int) (members: List(DispatchMember)) =
    match nthMember(member)(members) with
        | Some(found) ->
            match nthParameter(position)(found.parameters) with
                | Some((name, _annotation)) -> Some(name)
                | None -> None
        | None -> None

let recursive ownersAllName (name: Str) (members: List(DispatchMember)) (owners: List((Int, Int))) =
    match owners with
        | [] -> true
        | (member, position) :: rest -> parameterNameAt(member)(position)(members) == Some(name) && ownersAllName(name)(members)(rest)

let mkMember n = DispatchMember(name = "m" + Ashes.Text.fromInt(n), parameters = [("x" + Ashes.Text.fromInt(n % 2), Some(TypeName("Int"))), ("acc", None)])

let members = [mkMember(1), mkMember(2), mkMember(3)]

let agreed =
    match parameterNameAt(0)(0)(members) with
        | Some(name) -> ownersAllName(name)(members)([(1, 0), (2, 0), (0, 1)])
        | None -> false

Ashes.IO.print(Ashes.Text.fromInt(usedLength) + (if agreed
then "true"
else "false"))
