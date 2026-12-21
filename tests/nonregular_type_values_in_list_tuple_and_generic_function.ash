// expect: aa!,bb!,cc!,dd!1001
type T(a) =
    | L(a)
    | N(T(List(a)))

let churn n =
    (let recursive go k acc =
        match k with
            | 0 -> acc
            | _ -> go(k - 1)(Ashes.Text.fromInt(k) :: acc)
    in go(n)([]))

let recursive len xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + len(r)

let id x = x

let pair x y = (x, y)

let build s = N(N(L([[s, s + "!"]])))

let show t =
    match t with
        | N(N(L(xss))) ->
            match xss with
                | (a :: b :: _) :: _ -> a + b
                | _ -> "?"
        | _ -> "?"

let trees =
    [build("a"), build("b"), "c"
    |> build
    |> id]

let p =
    pair(build("d"))(1)

let noise = churn(1000)

let recursive showAll ts =
    match ts with
        | [] -> ""
        | t :: r -> show(t) + "," + showAll(r)
in
    match p with
        | (t, n) -> Ashes.IO.print(showAll(trees) + show(t) + Ashes.Text.fromInt(n + len(noise)))
