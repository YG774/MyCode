#include <stdio.h>

__declspec(dllexport) int F1(int x,int y);

int main(int argc,char *argv[])
{
    int i = F1(1,2);
    return 0;
}

int F1(int x,int y) {
    printf("1234567890\r\n");
    return x * 2 + y;
}

// gcc -shared -o 1.dll main.c -Wl,--out-implib,1.lib
