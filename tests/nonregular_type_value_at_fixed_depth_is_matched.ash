// expect: L7 N1:6 N2:21 x
type T(a) =
    | L(a)
    | N(T(List(a)))

let churn n =
    (let recursive go k acc =
        match k with
            | 0 -> acc
            | _ -> go(k - 1)(Ashes.Text.fromInt(k) :: acc)
    in go(n)([]))

let recursive sumInts xs =
    match xs with
        | [] -> 0
        | x :: r -> x + sumInts(r)

let make n = N(N(L([[n, n + 1], [n + 2]])))

let describe t =
    match t with
        | L(x) -> "L" + Ashes.Text.fromInt(x)
        | N(L(xs)) ->
            "N1:" + Ashes.Text.fromInt(sumInts(xs))
        | N(N(L(xss))) ->
            match xss with
                | first :: _ ->
                    "N2:" + Ashes.Text.fromInt(sumInts(first))
                | [] -> "N2:empty"
        | N(N(N(_))) -> "deep"

let t0 = L(7)

let t1 = N(L([1, 2, 3]))

let t2 = make(10)

let noise = churn(1000)

let t3 = N(N(N(L([[["x"]]]))))

let s3 =
    match t3 with
        | N(N(N(L(a)))) ->
            match a with
                | (b :: _) :: _ ->
                    match b with
                        | c :: _ -> c
                        | [] -> "?"
                | _ -> "?"
        | _ -> "?"
in Ashes.IO.print(describe(t0) + " " + describe(t1) + " " + describe(t2) + " " + s3)
