// expect: 45 M_g9 1000
type Def =
    | id: Int
    | compilerName: Str
    | tags: List(Str)

type Binding =
    | localName: Str
    | target: Def

let recursive resolve (name: Str) (bindings: List(Binding)) =
    match bindings with
        | [] -> None
        | Binding { localName = localName, target = target } :: rest ->
            if localName == name
            then
                target
                |> Ashes.Internal.deepCopy
                |> Some
            else resolve(name)(rest)

let fresh (n: Int) = [Binding(localName = "h", target = Def(id = 2, compilerName = "M_h", tags = ["x"])), Binding(localName = "g", target = Def(id = n, compilerName = "M_g" + Ashes.Text.fromInt(n), tags = ["t" + Ashes.Text.fromInt(n)]))]

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive length (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | _x :: rest -> length(rest)(acc + 1)

let recursive loop (n: Int) (acc: Int) (last: Maybe(Def)) =
    if n == 0
    then
        match last with
            | Some(Def { compilerName = name }) ->
                Ashes.Text.fromInt(acc) + " " + name + " " + Ashes.Text.fromInt(length(churn(1000)([]))(0))
            | None -> "none"
    else
        match n
        |> fresh
        |> resolve("g") with
            | Some(found) ->
                let kept = churn(1000)([])
                in
                    loop(n - 1)(acc + found.id + length(kept)(0) - 1000)(if n == 9
                    then Some(found)
                    else last)
            | None -> "missing"

None
|> loop(9)(0)
|> Ashes.IO.print
