// expect: 2893 2893
type T(a) =
    | L(a)
    | N(T(List(a)))

let build n = N(N(L([[Ashes.Text.fromInt(n)], [Ashes.Text.fromInt(n + 1)]])))

let weight t =
    match t with
        | N(N(L(xss))) ->
            match xss with
                | (a :: _) :: _ -> Ashes.Text.byteLength(a)
                | _ -> 0
        | _ -> 0

let recursive loop n acc =
    match n with
        | 0 -> acc
        | _ ->
            loop(n - 1)(acc + weight(build(n)))

let recursive keep n acc =
    match n with
        | 0 -> acc
        | _ -> keep(n - 1)(build(n) :: acc)

let recursive total ts =
    match ts with
        | [] -> 0
        | t :: r -> weight(t) + total(r)
in
    Ashes.IO.print(Ashes.Text.fromInt(loop(1000)(0)) + " " + Ashes.Text.fromInt([]
    |> keep(1000)
    |> total))
